#!/usr/bin/env python3
"""Unit tests for tools/plugins/build_plugins.py.

Origin: copied from the agent-plugins repository, tools/test_build_plugins.py at
commit bb56b84. Only the fake repository layout and the asserted paths were
changed: sources under plugins/src/, output under plugins/dist/, and the
marketplace source ./plugins/dist/claude/<name>.
"""
from __future__ import annotations

import contextlib
import io
import json
from pathlib import Path
import stat
import sys
import tempfile
import unittest

sys.path.insert(0, str(Path(__file__).resolve().parent))
import build_plugins as bp  # noqa: E402


class TemplateEngineTests(unittest.TestCase):
    def test_inline_var_rendering_and_unknown_var(self) -> None:
        text = "Read {{@instructions_file}} using {{@read_tool}}.\n"
        self.assertEqual(
            bp.render_template(text, "claude"),
            "Read CLAUDE.md using Read.\n",
        )
        self.assertEqual(
            bp.render_template(text, "antigravity"),
            "Read AGENTS.md using read_file.\n",
        )
        with self.assertRaises(bp.TemplateError):
            bp.render_template("Hello {{@does_not_exist}}", "claude")

    def test_custom_variables_dict(self) -> None:
        self.assertEqual(
            bp.render_template(
                "Hello {{@custom_var}}!",
                "claude",
                variables={"custom_var": "world"},
            ),
            "Hello world!",
        )
        with self.assertRaises(bp.TemplateError) as ctx:
            bp.render_template(
                "Hello {{@instructions_file}}",
                "claude",
                variables={"custom_var": "world"},
            )
        self.assertIn("instructions_file", str(ctx.exception))

    def test_conditionals_nested_inline_negated_and_comma(self) -> None:
        fm = (
            "---\n"
            "name: audit\n"
            "{{@if claude}}\n"
            "allowed-tools: Bash(*)\n"
            "{{@endif}}\n"
            "---\n"
        )
        self.assertEqual(
            bp.render_template(fm, "claude"),
            "---\nname: audit\nallowed-tools: Bash(*)\n---\n",
        )
        self.assertEqual(
            bp.render_template(fm, "antigravity"),
            "---\nname: audit\n---\n",
        )

        nested = (
            "{{@if claude, antigravity}}\n"
            "  {{@if not claude}}\n"
            "AG-only{{@if antigravity}} (inline){{@endif}}\n"
            "  {{@else}}\n"
            "Claude-only\n"
            "  {{@endif}}\n"
            "{{@endif}}\n"
        )
        self.assertEqual(bp.render_template(nested, "claude"), "Claude-only\n")
        self.assertEqual(bp.render_template(nested, "antigravity"), "AG-only (inline)\n")

    def test_collision_immunity_go_and_github_actions(self) -> None:
        text = (
            'template: "{{ if .Root }}{{ .Path }}{{ end }}"\n'
            "tag: ${{ steps.release.outputs.tag_name }}\n"
            "dir: {{@skill_dir}}/scripts/dump.mjs\n"
        )
        self.assertEqual(
            bp.render_template(text, "claude"),
            'template: "{{ if .Root }}{{ .Path }}{{ end }}"\n'
            "tag: ${{ steps.release.outputs.tag_name }}\n"
            "dir: ${CLAUDE_SKILL_DIR}/scripts/dump.mjs\n",
        )
        self.assertEqual(
            bp.render_template(text, "antigravity"),
            'template: "{{ if .Root }}{{ .Path }}{{ end }}"\n'
            "tag: ${{ steps.release.outputs.tag_name }}\n"
            "dir: <skill-dir>/scripts/dump.mjs\n",
        )

    def test_syntax_errors_and_brace_diagnostics(self) -> None:
        bad_cases = [
            "{{@if claude}}\nhello\n",
            "{{@else}}\n",
            "{{@endif}}\n",
            "{{@if claude}}\na\n{{@else}}\nb\n{{@else}}\nc\n{{@endif}}\n",
            "{{@if bogus}}\na\n{{@endif}}\n",
            "{{@if not bogus}}\na\n{{@endif}}\n",
            "{{@if not claude, antigravity}}\na\n{{@endif}}\n",
            "{{@unclosed\n",
            "{{@if claude}}{{@typo_var}}{{@endif}}",
        ]
        for case in bad_cases:
            with self.subTest(case=case):
                with self.assertRaises(bp.TemplateError):
                    bp.render_template(case, "claude")

        expected_msgs = [
            ("{{@if bogus}}\n{{@endif}}\n", "{{@if bogus}}"),
            ("{{@if claude, }}\n{{@endif}}\n", "{{@if claude,}}"),
            ("{{@else extra}}\n", "{{@else}}"),
            ("{{@endif extra}}\n", "{{@endif}}"),
        ]
        for case, expected_fragment in expected_msgs:
            with self.subTest(expected_fragment=expected_fragment):
                with self.assertRaises(bp.TemplateError) as ctx:
                    bp.render_template(case, "claude")
                self.assertIn(expected_fragment, str(ctx.exception))


class FrontmatterAndStaticChecksTests(unittest.TestCase):
    def _parse_text(self, content: str) -> dict[str, str]:
        with tempfile.TemporaryDirectory() as tmp:
            p = Path(tmp) / "SKILL.md"
            p.write_text(content, encoding="utf-8")
            return bp.parse_skill_frontmatter(p)

    def test_parse_block_scalars_and_comments(self) -> None:
        for indicator in (">", ">-", ">+", ">2-", ">- # fold comment"):
            with self.subTest(indicator=indicator):
                fm = self._parse_text(
                    f"---\nname: demo # inline comment\ndescription: {indicator}\n"
                    "  line one\n  line two\n---\nBody\n"
                )
                self.assertEqual(fm["name"], "demo")
                self.assertEqual(fm["description"], "line one line two")

        for indicator in ("|", "|-", "|+", "|2+ # literal"):
            with self.subTest(indicator=indicator):
                fm = self._parse_text(
                    f"---\nname: demo\ndescription: {indicator}\n"
                    "  alpha\n  # kept literal\n---\n"
                )
                self.assertEqual(fm["description"], "alpha\n# kept literal")

    def test_parse_multiline_quoted_and_plain_scalars(self) -> None:
        fm_dq = self._parse_text(
            '---\nname: "demo" # comment\n'
            'description: "first \\"quoted\\" line\n'
            '  path C:\\\\foo"\n---\n'
        )
        self.assertEqual(fm_dq["name"], "demo")
        self.assertEqual(fm_dq["description"], 'first "quoted" line path C:\\foo')

        fm_sq = self._parse_text(
            "---\nname: 'demo'\n"
            "description: 'it''s line one\n"
            "  and line two' # trailing\n---\n"
        )
        self.assertEqual(fm_sq["description"], "it's line one and line two")

        fm_plain = self._parse_text(
            "---\nname: demo#literal\n"
            "description: plain line one\n"
            "  plain line two # comment\n"
            "extra:\n"
            "  - list-item-not-scalar\n---\n"
        )
        self.assertEqual(fm_plain["name"], "demo#literal")
        self.assertEqual(fm_plain["description"], "plain line one plain line two")
        self.assertEqual(fm_plain["extra"], "")

    def test_parse_missing_fences_raises(self) -> None:
        with self.assertRaises(bp.BuildError):
            self._parse_text("name: no-fence\n")
        with self.assertRaises(bp.BuildError):
            self._parse_text("---\nname: unclosed\n")


class ManifestAndBuildTests(unittest.TestCase):
    def _create_sample_repo(self, root: Path) -> None:
        (root / "plugins" / "src" / "plugins" / "alpha" / "skills" / "one").mkdir(parents=True)
        (root / "plugins" / "src" / "plugins" / "alpha" / "claude" / "hooks").mkdir(parents=True)
        (root / "plugins" / "src" / "plugins" / "alpha" / "antigravity").mkdir(parents=True)
        (root / "plugins" / "src" / "plugins" / "beta" / "skills" / "two").mkdir(parents=True)

        (root / "plugins" / "src" / "catalog.json").write_text(
            json.dumps(
                {
                    "name": "test-market",
                    "owner": {"name": "Tester"},
                    "description": "Test catalog",
                    "claude": {"allowCrossMarketplaceDependenciesOn": ["official"]},
                    "plugins": ["alpha", "beta"],
                }
            ),
            encoding="utf-8",
        )
        (root / "plugins" / "src" / "plugins" / "alpha" / "plugin.json").write_text(
            json.dumps(
                {
                    "name": "alpha",
                    "displayName": "Alpha",
                    "version": "1.0.0",
                    "description": "Alpha plugin",
                    "targets": ["claude", "antigravity"],
                }
            ),
            encoding="utf-8",
        )
        (root / "plugins" / "src" / "plugins" / "alpha" / "skills" / "one" / "SKILL.md").write_text(
            "---\nname: one\ndescription: Skill one using {{@instructions_file}}.\n---\n",
            encoding="utf-8",
        )
        script = root / "plugins" / "src" / "plugins" / "alpha" / "skills" / "one" / "run.sh"
        script.write_text("#!/bin/sh\necho ok\n", encoding="utf-8")
        script.chmod(0o755)

        (root / "plugins" / "src" / "plugins" / "alpha" / "claude" / "hooks" / "hooks.json").write_text(
            '{"hooks": {}}\n', encoding="utf-8"
        )
        (root / "plugins" / "src" / "plugins" / "alpha" / "antigravity" / "hooks.json").write_text(
            '{"guard": {"enabled": true}}\n', encoding="utf-8"
        )

        # beta targets claude only, and omits optional description
        (root / "plugins" / "src" / "plugins" / "beta" / "plugin.json").write_text(
            json.dumps(
                {
                    "name": "beta",
                    "version": "0.1.0",
                    "targets": ["claude"],
                }
            ),
            encoding="utf-8",
        )
        (root / "plugins" / "src" / "plugins" / "beta" / "skills" / "two" / "SKILL.md").write_text(
            "---\nname: two\ndescription: Skill two.\n---\n",
            encoding="utf-8",
        )

    def _run_quiet(self, fn, *args, **kwargs):
        buf = io.StringIO()
        with contextlib.redirect_stdout(buf):
            res = fn(*args, **kwargs)
        return res, buf.getvalue()

    def test_manifest_emission_claude_vs_antigravity(self) -> None:
        meta = {
            "name": "security",
            "displayName": "Security",
            "version": "1.1.0",
            "description": "Security audit.",
            "author": {"name": "Sean McCarthy"},
            "targets": ["claude", "antigravity"],
            "claude": {"dependencies": ["security-guidance@claude-plugins-official"]},
            "antigravity": {"suggestedPrompts": ["Run a security audit"]},
        }
        claude_rel, claude_raw = bp.emit_manifest(meta, "claude")
        self.assertEqual(claude_rel, Path(".claude-plugin") / "plugin.json")
        claude_json = json.loads(claude_raw)
        self.assertEqual(
            claude_json["dependencies"], ["security-guidance@claude-plugins-official"]
        )
        self.assertNotIn("targets", claude_json)
        self.assertNotIn("displayName", claude_json)
        self.assertNotIn("antigravity", claude_json)

        ag_rel, ag_raw = bp.emit_manifest(meta, "antigravity")
        self.assertEqual(ag_rel, Path("plugin.json"))
        ag_json = json.loads(ag_raw)
        self.assertEqual(ag_json["$schema"], bp.ANTIGRAVITY_SCHEMA)
        self.assertEqual(ag_json["displayName"], "Security")
        self.assertEqual(ag_json["suggestedPrompts"], ["Run a security audit"])
        self.assertNotIn("targets", ag_json)
        self.assertNotIn("claude", ag_json)
        self.assertNotIn("dependencies", ag_json)

    def test_targets_filtering_overlays_staleness_and_single_target_build(self) -> None:
        with tempfile.TemporaryDirectory() as tmp:
            repo = Path(tmp)
            self._create_sample_repo(repo)
            rc, _ = self._run_quiet(bp.cmd_build, repo, bp.VALID_TARGETS)
            self.assertEqual(rc, 0)

            # Target filtering
            self.assertTrue((repo / "plugins" / "dist" / "claude" / "alpha").is_dir())
            self.assertTrue((repo / "plugins" / "dist" / "claude" / "beta").is_dir())
            self.assertTrue((repo / "plugins" / "dist" / "antigravity" / "alpha").is_dir())
            self.assertFalse((repo / "plugins" / "dist" / "antigravity" / "beta").exists())

            # Target overlays
            self.assertTrue(
                (repo / "plugins" / "dist" / "claude" / "alpha" / "hooks" / "hooks.json").is_file()
            )
            self.assertFalse((repo / "plugins" / "dist" / "claude" / "alpha" / "hooks.json").exists())
            self.assertTrue(
                (repo / "plugins" / "dist" / "antigravity" / "alpha" / "hooks.json").is_file()
            )
            self.assertFalse((repo / "plugins" / "dist" / "antigravity" / "alpha" / "hooks").exists())

            # Executable bit preserved
            emitted_script = (
                repo / "plugins" / "dist" / "antigravity" / "alpha" / "skills" / "one" / "run.sh"
            )
            self.assertTrue(bool(emitted_script.stat().st_mode & stat.S_IXUSR))

            # Marketplace reflects claude-targeted plugins even when description is omitted
            mp = json.loads(
                (repo / ".claude-plugin" / "marketplace.json").read_text(encoding="utf-8")
            )
            self.assertEqual([p["name"] for p in mp["plugins"]], ["alpha", "beta"])
            self.assertEqual(mp["plugins"][0]["source"], "./plugins/dist/claude/alpha")
            self.assertEqual(mp["plugins"][1]["description"], "")

            # Clean check passes
            self.assertEqual(bp.find_staleness(repo), [])
            rc, _ = self._run_quiet(bp.cmd_check, repo)
            self.assertEqual(rc, 0)

            # Executable-bit drift fails check
            emitted_script.chmod(0o644)
            self.assertTrue(
                any("executable bit differs" in d for d in bp.find_staleness(repo))
            )

            # Single-target build updates only antigravity without touching claude/marketplace
            claude_marker = repo / "plugins" / "dist" / "claude" / "alpha" / "keep.txt"
            claude_marker.write_text("preserved\n", encoding="utf-8")
            mp_path = repo / ".claude-plugin" / "marketplace.json"
            mp_path.write_text('{"custom": true}\n', encoding="utf-8")

            rc, _ = self._run_quiet(bp.cmd_build, repo, ("antigravity",))
            self.assertEqual(rc, 0)
            self.assertTrue(bool(emitted_script.stat().st_mode & stat.S_IXUSR))
            self.assertTrue(claude_marker.is_file())
            self.assertEqual(mp_path.read_text(encoding="utf-8"), '{"custom": true}\n')

            # Restore claude target, then test content & extra-file staleness
            rc, _ = self._run_quiet(bp.cmd_build, repo, ("claude",))
            self.assertEqual(rc, 0)
            self.assertFalse(claude_marker.exists())
            skill_dst = (
                repo / "plugins" / "dist" / "claude" / "alpha" / "skills" / "one" / "SKILL.md"
            )
            skill_dst.write_text("tampered\n", encoding="utf-8")
            self.assertTrue(any("content differs" in d for d in bp.find_staleness(repo)))
            rc, _ = self._run_quiet(bp.cmd_check, repo)
            self.assertEqual(rc, 1)

            self._run_quiet(bp.cmd_build, repo, bp.VALID_TARGETS)
            extra = repo / "plugins" / "dist" / "antigravity" / "alpha" / "extra.txt"
            extra.write_text("stale\n", encoding="utf-8")
            self.assertTrue(any("stale/extra" in d for d in bp.find_staleness(repo)))
            rc, _ = self._run_quiet(bp.cmd_check, repo)
            self.assertEqual(rc, 1)

    def test_static_checks_catch_invalid_emitted_content(self) -> None:
        with tempfile.TemporaryDirectory() as tmp:
            repo = Path(tmp)
            self._create_sample_repo(repo)
            self._run_quiet(bp.cmd_build, repo, bp.VALID_TARGETS)
            self.assertEqual(bp.run_static_checks(repo), [])

            # 1. >1024-char description via >+ block scalar and multiline quoted scalar
            long_desc = "x" * 1025
            ag_skill = repo / "plugins" / "dist" / "antigravity" / "alpha" / "skills" / "one" / "SKILL.md"
            ag_skill.write_text(
                f"---\nname: one\ndescription: >+\n  {long_desc}\n---\n",
                encoding="utf-8",
            )
            errs = bp.run_static_checks(repo)
            self.assertTrue(any("exceeds 1024 chars" in e for e in errs))

            ag_skill.write_text(
                f'---\nname: one\ndescription: "short\n  {long_desc}"\n---\n',
                encoding="utf-8",
            )
            errs = bp.run_static_checks(repo)
            self.assertTrue(any("exceeds 1024 chars" in e for e in errs))

            # 2. Frontmatter name != directory
            ag_skill.write_text(
                "---\nname: wrong-name\ndescription: Valid.\n---\n", encoding="utf-8"
            )
            errs = bp.run_static_checks(repo)
            self.assertTrue(any("!= directory" in e for e in errs))

            # 3. Leftover {{@ and CLAUDE_SKILL_DIR in antigravity
            ag_skill.write_text(
                "---\nname: one\ndescription: Valid.\n---\n${CLAUDE_SKILL_DIR} {{@foo}}\n",
                encoding="utf-8",
            )
            errs = bp.run_static_checks(repo)
            self.assertTrue(any("unexpanded template marker" in e for e in errs))
            self.assertTrue(any("leftover CLAUDE_SKILL_DIR" in e for e in errs))

            # 4. Missing SKILL.md
            ag_skill.unlink()
            errs = bp.run_static_checks(repo)
            self.assertTrue(any("Missing SKILL.md" in e for e in errs))

    def test_overlay_guards_and_top_level_junk_filtering(self) -> None:
        # Reject reserved client manifest dirs in overlays and root
        for client_dir in (".antigravity-plugin", ".claude-plugin", ".gemini-plugin"):
            with self.subTest(client_dir=client_dir):
                with tempfile.TemporaryDirectory() as tmp:
                    repo = Path(tmp)
                    self._create_sample_repo(repo)
                    bad = (
                        repo / "plugins" / "src" / "plugins" / "alpha" / "antigravity" / client_dir / "plugin.json"
                    )
                    bad.parent.mkdir(parents=True)
                    bad.write_text('{"name": "shadow"}\n', encoding="utf-8")
                    with self.assertRaises(bp.BuildError):
                        self._run_quiet(bp.cmd_build, repo, bp.VALID_TARGETS)

                with tempfile.TemporaryDirectory() as tmp:
                    repo = Path(tmp)
                    self._create_sample_repo(repo)
                    bad_root = repo / "plugins" / "src" / "plugins" / "alpha" / client_dir
                    bad_root.mkdir(parents=True)
                    (bad_root / "plugin.json").write_text('{"name": "root"}\n', encoding="utf-8")
                    with self.assertRaises(bp.BuildError):
                        self._run_quiet(bp.cmd_build, repo, bp.VALID_TARGETS)

        # Skip top-level .DS_Store and __pycache__
        with tempfile.TemporaryDirectory() as tmp:
            repo = Path(tmp)
            self._create_sample_repo(repo)
            (repo / "plugins" / "src" / "plugins" / "alpha" / ".DS_Store").write_bytes(b"junk")
            pycache = repo / "plugins" / "src" / "plugins" / "alpha" / "__pycache__"
            pycache.mkdir()
            (pycache / "mod.pyc").write_bytes(b"pyc")
            rc, _ = self._run_quiet(bp.cmd_build, repo, bp.VALID_TARGETS)
            self.assertEqual(rc, 0)
            self.assertFalse((repo / "plugins" / "dist" / "claude" / "alpha" / ".DS_Store").exists())
            self.assertFalse((repo / "plugins" / "dist" / "antigravity" / "alpha" / ".DS_Store").exists())
            self.assertFalse((repo / "plugins" / "dist" / "claude" / "alpha" / "__pycache__").exists())
            self.assertFalse((repo / "plugins" / "dist" / "antigravity" / "alpha" / "__pycache__").exists())

    def test_catalog_manifest_errors_and_empty_cmd_list(self) -> None:
        # Empty catalog succeeds in cmd_list
        with tempfile.TemporaryDirectory() as tmp:
            repo = Path(tmp)
            (repo / "plugins" / "src" / "plugins").mkdir(parents=True)
            (repo / "plugins" / "src" / "catalog.json").write_text(
                json.dumps(
                    {
                        "name": "empty",
                        "owner": {"name": "Tester"},
                        "description": "Empty",
                        "plugins": [],
                    }
                ),
                encoding="utf-8",
            )
            rc, out = self._run_quiet(bp.cmd_list, repo)
            self.assertEqual(rc, 0)
            self.assertIn("Plugin", out)

        # Malformed JSON & non-object JSON in catalog.json
        for bad_json in ("{not valid json", "[]"):
            with self.subTest(bad_json=bad_json):
                with tempfile.TemporaryDirectory() as tmp:
                    repo = Path(tmp)
                    (repo / "plugins" / "src" / "plugins").mkdir(parents=True)
                    cat = repo / "plugins" / "src" / "catalog.json"
                    cat.write_text(bad_json, encoding="utf-8")
                    with self.assertRaises(bp.BuildError) as ctx:
                        bp.load_catalog(repo)
                    self.assertIn("catalog.json", str(ctx.exception))

        # Malformed JSON in plugin.json
        with tempfile.TemporaryDirectory() as tmp:
            repo = Path(tmp)
            self._create_sample_repo(repo)
            (repo / "plugins" / "src" / "plugins" / "alpha" / "plugin.json").write_text(
                "{bad", encoding="utf-8"
            )
            with self.assertRaises(bp.BuildError) as ctx:
                bp.load_catalog(repo)
            self.assertIn("plugin.json", str(ctx.exception))

        # Catalog / disk mismatch
        with tempfile.TemporaryDirectory() as tmp:
            repo = Path(tmp)
            self._create_sample_repo(repo)
            (repo / "plugins" / "src" / "plugins" / "orphan").mkdir()
            with self.assertRaises(bp.BuildError) as ctx:
                bp.load_catalog(repo)
            self.assertIn("orphan", str(ctx.exception))


if __name__ == "__main__":
    unittest.main()
