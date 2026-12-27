#!/usr/bin/env python3
"""Build, check, validate, and list dual-target plugins from canonical sources.

Reads canonical plugin definitions under plugins/src/ and emits target-specific
plugin packages under plugins/dist/claude/ and plugins/dist/antigravity/ plus
.claude-plugin/marketplace.json. Uses Python 3 standard library only.

Origin: copied from the agent-plugins repository, tools/build_plugins.py at
commit bb56b84. Only path resolution was changed, so a later re-copy is a small
diff:

- REPO_ROOT is two levels above this file (tools/plugins/), not one.
- New constants SRC_DIR (plugins/src), DIST_DIR (plugins/dist), and
  MARKETPLACE_PATH (.claude-plugin/marketplace.json), relative to the root,
  replace the hard-coded "src", "dist", and ".claude-plugin" joins in
  load_catalog, build_into, cmd_build, find_staleness, run_static_checks
  (including the antigravity CLAUDE_SKILL_DIR check), cmd_validate, and
  cmd_list.
- Each marketplace plugin's source is ./plugins/dist/claude/<name>.
- Paths in messages, help text, and the docstring name the new locations,
  and the regenerate hint names tools/plugins/build_plugins.py.
"""
from __future__ import annotations

import argparse
from dataclasses import dataclass
import filecmp
import json
from pathlib import Path
import re
import shutil
import stat
import subprocess
import sys
import tempfile
from typing import Any

REPO_ROOT = Path(__file__).resolve().parents[2]
SRC_DIR = Path("plugins") / "src"
DIST_DIR = Path("plugins") / "dist"
MARKETPLACE_PATH = Path(".claude-plugin") / "marketplace.json"
ANTIGRAVITY_SCHEMA = "https://antigravity.google/schemas/v1/plugin.json"

VALID_TARGETS = ("claude", "antigravity")

TARGET_VARS: dict[str, dict[str, str]] = {
    "claude": {
        "target": "claude",
        "agent_name": "Claude Code",
        "skill_dir": "${CLAUDE_SKILL_DIR}",
        "assets_dir": "${CLAUDE_SKILL_DIR}/assets/",
        "instructions_file": "CLAUDE.md",
        "rules_dir": ".claude/rules/",
        "agents_dir": ".claude/agents/",
        "agent_config_dir": ".claude/",
        "openspec_tools": "claude",
        "ask_tool": "AskUserQuestion",
        "subagent_tool": "Agent",
        "message_tool": "SendMessage",
        "read_tool": "Read",
        "model_fast": "haiku",
        "model_default": "sonnet",
        "model_strong": "opus",
    },
    "antigravity": {
        "target": "antigravity",
        "agent_name": "Antigravity",
        "skill_dir": "<skill-dir>",
        "assets_dir": "assets/",
        "instructions_file": "AGENTS.md",
        "rules_dir": ".agents/rules/",
        "agents_dir": ".agents/agents/",
        "agent_config_dir": ".agents/",
        "openspec_tools": "claude,antigravity",
        "ask_tool": "ask_question",
        "subagent_tool": "invoke_subagent",
        "message_tool": "send_message",
        "read_tool": "read_file",
        "model_fast": "flash_lite",
        "model_default": "inherit",
        "model_strong": "pro",
    },
}

KNOWN_VARS: frozenset[str] = frozenset(TARGET_VARS["claude"].keys())

_VAR_NAME_RE = re.compile(r"^[a-z][a-z0-9_.]*$")
_WHITESPACE_ONLY_RE = re.compile(r"^[ \t\r\n]*$")
_BLOCK_SCALAR_RE = re.compile(r"^([>|])(?:[+-]\d*|\d*[+-]?)?(?:\s+#.*)?$")
_YAML_KEY_RE = re.compile(r"^([A-Za-z0-9_-]+):\s*(.*)$")

RESERVED_CLIENT_DIRS: frozenset[str] = frozenset(
    {".claude-plugin", ".antigravity-plugin", ".gemini-plugin"}
)

_CLAUDE_PORTABLE_FIELDS = ("homepage", "repository", "license", "keywords")
_ANTIGRAVITY_OPTIONAL_FIELDS = (
    "disabled",
    "logo",
    "suggestedPrompts",
    "skills",
    "homepage",
    "repository",
    "license",
    "keywords",
    "extensions",
)


class BuildError(Exception):
    """Raised when catalog or manifest inputs are invalid."""


class TemplateError(Exception):
    """Raised when a template tag or block structure is invalid."""

    def __init__(self, source: Path | str, line: int, message: str) -> None:
        self.source = str(source)
        self.line = line
        self.message = message
        super().__init__(f"{self.source}:{self.line}: {self.message}")


@dataclass(frozen=True)
class Token:
    kind: str  # TEXT, VAR, IF, ELSE, ENDIF
    value: Any
    line: int


@dataclass
class TextNode:
    text: str


@dataclass
class VarNode:
    name: str
    line: int


@dataclass
class IfNode:
    negated: bool
    targets: tuple[str, ...]
    then_nodes: list[Any]
    else_nodes: list[Any]
    line: int


def _parse_condition(cond: str, source: Path | str, line: int) -> tuple[bool, tuple[str, ...]]:
    stripped = cond.strip()
    if not stripped:
        raise TemplateError(source, line, "Empty condition in {{@if}}")

    negated = False
    rest = stripped
    if stripped == "not" or re.match(r"^not\s+", stripped):
        negated = True
        rest = stripped[3:].strip()
        if not rest:
            raise TemplateError(source, line, "Missing target name after 'not' in {{@if}}")

    parts = [p.strip() for p in rest.split(",")]
    if any(not p for p in parts):
        raise TemplateError(source, line, f"Malformed target list in {{{{@if {cond}}}}}")
    if negated and len(parts) > 1:
        raise TemplateError(
            source, line, f"'not' expects a single target name, got {cond!r}"
        )

    for name in parts:
        if name not in VALID_TARGETS:
            raise TemplateError(
                source, line, f"Unknown target {name!r} in {{{{@if {cond}}}}}"
            )
    return negated, tuple(parts)


def _tokenize_line(
    raw_line: str,
    line_no: int,
    source: Path | str,
    known_vars: frozenset[str] = KNOWN_VARS,
) -> list[Token]:
    tokens: list[Token] = []
    pos = 0
    length = len(raw_line)
    while pos < length:
        start = raw_line.find("{{@", pos)
        if start == -1:
            tokens.append(Token("TEXT", raw_line[pos:], line_no))
            break
        if start > pos:
            tokens.append(Token("TEXT", raw_line[pos:start], line_no))
        end = raw_line.find("}}", start + 3)
        if end == -1:
            raise TemplateError(source, line_no, "Unclosed template tag '{{@'")
        inner_raw = raw_line[start + 3 : end]
        if "{{@" in inner_raw:
            raise TemplateError(source, line_no, "Nested '{{@' inside template tag")
        inner = inner_raw.strip()
        if not inner:
            raise TemplateError(source, line_no, "Empty template tag '{{@}}'")
        if inner == "if" or re.match(r"^if\s+", inner):
            cond = inner[2:].strip()
            tokens.append(
                Token("IF", _parse_condition(cond, source, line_no), line_no)
            )
        elif inner == "else" or re.match(r"^else\b", inner):
            if inner != "else":
                raise TemplateError(
                    source, line_no, f"{{{{@else}}}} takes no arguments, got {inner!r}"
                )
            tokens.append(Token("ELSE", None, line_no))
        elif inner == "endif" or re.match(r"^endif\b", inner):
            if inner != "endif":
                raise TemplateError(
                    source, line_no, f"{{{{@endif}}}} takes no arguments, got {inner!r}"
                )
            tokens.append(Token("ENDIF", None, line_no))
        elif _VAR_NAME_RE.match(inner):
            if inner not in known_vars:
                raise TemplateError(
                    source, line_no, f"Unknown template variable {inner!r}"
                )
            tokens.append(Token("VAR", inner, line_no))
        else:
            raise TemplateError(
                source, line_no, f"Invalid template directive or variable: {inner!r}"
            )
        pos = end + 2
    return tokens


def _tokenize_template(
    text: str,
    source: Path | str,
    known_vars: frozenset[str] = KNOWN_VARS,
) -> list[Token]:
    """Tokenize template text and strip standalone block-directive lines."""
    all_tokens: list[Token] = []
    for line_no, raw_line in enumerate(text.splitlines(keepends=True), start=1):
        line_tokens = _tokenize_line(raw_line, line_no, source, known_vars)
        directives = [t for t in line_tokens if t.kind in ("IF", "ELSE", "ENDIF")]
        vars_in_line = [t for t in line_tokens if t.kind == "VAR"]
        texts = [t for t in line_tokens if t.kind == "TEXT"]
        if (
            len(directives) == 1
            and not vars_in_line
            and all(_WHITESPACE_ONLY_RE.match(t.value) for t in texts)
        ):
            all_tokens.append(directives[0])
        else:
            all_tokens.extend(line_tokens)
    return all_tokens


def _parse_tokens(
    tokens: list[Token], source: Path | str
) -> list[Any]:
    root_nodes: list[Any] = []
    # Stack entries: [if_token, then_nodes, else_nodes, in_else]
    stack: list[list[Any]] = []

    def current_list() -> list[Any]:
        if not stack:
            return root_nodes
        frame = stack[-1]
        return frame[2] if frame[3] else frame[1]

    for tok in tokens:
        if tok.kind == "TEXT":
            current_list().append(TextNode(tok.value))
        elif tok.kind == "VAR":
            current_list().append(VarNode(tok.value, tok.line))
        elif tok.kind == "IF":
            stack.append([tok, [], [], False])
        elif tok.kind == "ELSE":
            if not stack:
                raise TemplateError(source, tok.line, "Stray {{@else}} without matching {{@if}}")
            if stack[-1][3]:
                raise TemplateError(source, tok.line, "Duplicate {{@else}} in {{@if}} block")
            stack[-1][3] = True
        elif tok.kind == "ENDIF":
            if not stack:
                raise TemplateError(source, tok.line, "Stray {{@endif}} without matching {{@if}}")
            if_tok, then_nodes, else_nodes, _ = stack.pop()
            negated, targets = if_tok.value
            current_list().append(
                IfNode(negated, targets, then_nodes, else_nodes, if_tok.line)
            )

    if stack:
        unclosed_tok = stack[-1][0]
        raise TemplateError(
            source, unclosed_tok.line, "Unclosed {{@if}} block (missing {{@endif}})"
        )
    return root_nodes


def _eval_nodes(
    nodes: list[Any], target: str, variables: dict[str, str], source: Path | str
) -> str:
    out: list[str] = []
    for node in nodes:
        if isinstance(node, TextNode):
            out.append(node.text)
        elif isinstance(node, VarNode):
            if node.name not in variables:
                raise TemplateError(source, node.line, f"Unknown template variable {node.name!r}")
            out.append(variables[node.name])
        elif isinstance(node, IfNode):
            matched = target in node.targets
            take_then = (not matched) if node.negated else matched
            branch = node.then_nodes if take_then else node.else_nodes
            out.append(_eval_nodes(branch, target, variables, source))
    return "".join(out)


def render_template(
    text: str,
    target: str,
    source: Path | str = "<string>",
    variables: dict[str, str] | None = None,
) -> str:
    """Render a template string containing {{@...}} directives for a single target."""
    if target not in VALID_TARGETS:
        raise BuildError(f"Unknown target {target!r}")
    resolved_vars = variables if variables is not None else TARGET_VARS[target]
    tokens = _tokenize_template(text, source, frozenset(resolved_vars.keys()))
    ast = _parse_tokens(tokens, source)
    return _eval_nodes(ast, target, resolved_vars, source)


def _dump_json(data: Any) -> str:
    return json.dumps(data, indent=2, ensure_ascii=False) + "\n"


def emit_manifest(meta: dict[str, Any], target: str) -> tuple[Path, str]:
    """Build the target-specific manifest relative path and serialized JSON content."""
    name = meta["name"]
    if target == "claude":
        manifest: dict[str, Any] = {"name": name}
        for key in ("version", "description", "author"):
            if key in meta:
                manifest[key] = meta[key]
        for key in _CLAUDE_PORTABLE_FIELDS:
            if key in meta:
                manifest[key] = meta[key]
        claude_extra = meta.get("claude", {})
        if not isinstance(claude_extra, dict):
            raise BuildError(f"Plugin {name!r}: 'claude' override must be an object")
        for key, val in claude_extra.items():
            manifest[key] = val
        return Path(".claude-plugin") / "plugin.json", _dump_json(manifest)

    if target == "antigravity":
        manifest = {
            "$schema": ANTIGRAVITY_SCHEMA,
            "name": name,
        }
        if "displayName" in meta:
            manifest["displayName"] = meta["displayName"]
        for key in ("version", "description", "author"):
            if key in meta:
                manifest[key] = meta[key]
        for key in _ANTIGRAVITY_OPTIONAL_FIELDS:
            if key in meta:
                manifest[key] = meta[key]
        ag_extra = meta.get("antigravity", {})
        if not isinstance(ag_extra, dict):
            raise BuildError(f"Plugin {name!r}: 'antigravity' override must be an object")
        for key, val in ag_extra.items():
            manifest[key] = val
        return Path("plugin.json"), _dump_json(manifest)

    raise BuildError(f"Unknown target {target!r}")


def emit_claude_marketplace(
    catalog: dict[str, Any], plugin_metas: list[dict[str, Any]]
) -> str:
    """Build .claude-plugin/marketplace.json from catalog metadata and Claude plugins."""
    marketplace: dict[str, Any] = {
        "name": catalog["name"],
        "owner": catalog["owner"],
        "description": catalog["description"],
    }
    claude_extra = catalog.get("claude", {})
    if not isinstance(claude_extra, dict):
        raise BuildError("catalog.json: 'claude' field must be an object")
    for key, val in claude_extra.items():
        marketplace[key] = val

    entries = []
    for meta in plugin_metas:
        targets = meta.get("targets", list(VALID_TARGETS))
        if "claude" not in targets:
            continue
        entries.append(
            {
                "name": meta["name"],
                "source": f"./{(DIST_DIR / 'claude' / meta['name']).as_posix()}",
                "description": meta.get("description", ""),
            }
        )
    marketplace["plugins"] = entries
    return _dump_json(marketplace)


def _load_json_object(path: Path) -> dict[str, Any]:
    try:
        data = json.loads(path.read_text(encoding="utf-8"))
    except (OSError, json.JSONDecodeError) as exc:
        raise BuildError(f"{path}: invalid JSON: {exc}") from exc
    if not isinstance(data, dict):
        raise BuildError(f"{path}: expected a JSON object")
    return data


def load_catalog(repo_root: Path) -> tuple[dict[str, Any], list[dict[str, Any]]]:
    """Load plugins/src/catalog.json and validate plugin directory alignment."""
    src_dir = repo_root / SRC_DIR
    catalog_path = src_dir / "catalog.json"
    if not catalog_path.is_file():
        raise BuildError(f"Missing catalog file: {catalog_path}")
    catalog = _load_json_object(catalog_path)

    for req in ("name", "owner", "description", "plugins"):
        if req not in catalog:
            raise BuildError(f"{catalog_path}: missing required key {req!r}")
    if not isinstance(catalog["plugins"], list) or not all(
        isinstance(p, str) for p in catalog["plugins"]
    ):
        raise BuildError(f"{catalog_path}: 'plugins' must be a list of plugin names")

    plugins_dir = src_dir / "plugins"
    if not plugins_dir.is_dir():
        raise BuildError(f"Missing plugins directory: {plugins_dir}")

    listed = catalog["plugins"]
    if len(listed) != len(set(listed)):
        raise BuildError(f"{catalog_path}: duplicate plugin names in 'plugins'")

    on_disk = sorted(p.name for p in plugins_dir.iterdir() if p.is_dir())
    listed_set = set(listed)
    disk_set = set(on_disk)
    if listed_set != disk_set:
        missing_from_catalog = sorted(disk_set - listed_set)
        missing_from_disk = sorted(listed_set - disk_set)
        parts = []
        if missing_from_catalog:
            parts.append(f"not listed in catalog.json: {missing_from_catalog}")
        if missing_from_disk:
            parts.append(f"missing on disk under plugins/src/plugins/:{missing_from_disk}")
        raise BuildError("Catalog/source mismatch: " + "; ".join(parts))

    metas: list[dict[str, Any]] = []
    for name in listed:
        manifest_path = plugins_dir / name / "plugin.json"
        if not manifest_path.is_file():
            raise BuildError(f"Missing canonical plugin manifest: {manifest_path}")
        meta = _load_json_object(manifest_path)
        if meta.get("name") != name:
            raise BuildError(
                f"{manifest_path}: 'name' ({meta.get('name')!r}) must match directory ({name!r})"
            )
        targets = meta.get("targets", list(VALID_TARGETS))
        if not isinstance(targets, list) or not targets:
            raise BuildError(f"{manifest_path}: 'targets' must be a non-empty list")
        for t in targets:
            if t not in VALID_TARGETS:
                raise BuildError(f"{manifest_path}: unknown target {t!r}")
        metas.append(meta)

    return catalog, metas


def _copy_or_render_file(src_file: Path, dst_file: Path, target: str) -> None:
    dst_file.parent.mkdir(parents=True, exist_ok=True)
    raw = src_file.read_bytes()
    if b"{{@" not in raw:
        dst_file.write_bytes(raw)
    else:
        try:
            text = raw.decode("utf-8")
        except UnicodeDecodeError as exc:
            raise BuildError(f"Binary file {src_file} unexpectedly contains '{{{{@'") from exc
        rendered = render_template(text, target, source=src_file)
        with dst_file.open("w", encoding="utf-8", newline="\n") as fh:
            fh.write(rendered)
    shutil.copymode(src_file, dst_file)


def _copy_tree_rendered(src_root: Path, dst_root: Path, target: str) -> None:
    for item in sorted(src_root.rglob("*")):
        if item.is_dir():
            continue
        if "__pycache__" in item.parts or item.name == ".DS_Store":
            continue
        rel = item.relative_to(src_root)
        _copy_or_render_file(item, dst_root / rel, target)


def _emit_plugin(
    src_plugin_dir: Path, meta: dict[str, Any], target_dist_dir: Path, target: str
) -> list[str]:
    plugin_out = target_dist_dir / meta["name"]
    plugin_out.mkdir(parents=True, exist_ok=True)

    manifest_rel, manifest_json = emit_manifest(meta, target)
    manifest_dst = plugin_out / manifest_rel
    manifest_dst.parent.mkdir(parents=True, exist_ok=True)
    manifest_dst.write_text(manifest_json, encoding="utf-8")

    reserved_dirs = set(VALID_TARGETS)
    for child in sorted(src_plugin_dir.iterdir()):
        if child.name in ("plugin.json", ".DS_Store", "__pycache__"):
            continue
        if child.is_dir() and child.name in reserved_dirs:
            continue
        if child.name in RESERVED_CLIENT_DIRS:
            raise BuildError(
                f"{child}: client-specific manifest directories are not allowed inside plugins/src/plugins/"
            )
        if child.is_dir():
            _copy_tree_rendered(child, plugin_out / child.name, target)
        elif child.is_file():
            _copy_or_render_file(child, plugin_out / child.name, target)

    overlay_dir = src_plugin_dir / target
    if overlay_dir.is_dir():
        for item in sorted(overlay_dir.rglob("*")):
            if item.is_dir():
                continue
            if "__pycache__" in item.parts or item.name == ".DS_Store":
                continue
            rel = item.relative_to(overlay_dir)
            if rel == manifest_rel or rel.parts[0] in RESERVED_CLIENT_DIRS:
                raise BuildError(
                    f"{item}: target overlay must not define client manifest path {rel}"
                )
            _copy_or_render_file(item, plugin_out / rel, target)

    skills_dir = plugin_out / "skills"
    if not skills_dir.is_dir():
        return []
    return sorted(
        d.name for d in skills_dir.iterdir() if d.is_dir() and (d / "SKILL.md").is_file()
    )


def build_into(
    repo_root: Path,
    dist_root: Path,
    marketplace_path: Path,
    targets: tuple[str, ...] = VALID_TARGETS,
) -> dict[str, list[tuple[str, list[str]]]]:
    """Build plugins for the specified targets into dist_root and marketplace_path."""
    catalog, metas = load_catalog(repo_root)
    plugins_src = repo_root / SRC_DIR / "plugins"
    summary: dict[str, list[tuple[str, list[str]]]] = {t: [] for t in targets}

    for target in targets:
        target_dir = dist_root / target
        if target_dir.exists():
            shutil.rmtree(target_dir)
        target_dir.mkdir(parents=True, exist_ok=True)
        for meta in metas:
            plugin_targets = meta.get("targets", list(VALID_TARGETS))
            if target not in plugin_targets:
                continue
            skills = _emit_plugin(plugins_src / meta["name"], meta, target_dir, target)
            summary[target].append((meta["name"], skills))

    if "claude" in targets:
        marketplace_path.parent.mkdir(parents=True, exist_ok=True)
        marketplace_path.write_text(
            emit_claude_marketplace(catalog, metas), encoding="utf-8"
        )

    return summary


def cmd_build(repo_root: Path, targets: tuple[str, ...]) -> int:
    with tempfile.TemporaryDirectory() as tmp:
        tmp_path = Path(tmp)
        staged_dist = tmp_path / "dist"
        staged_marketplace = tmp_path / "marketplace.json"
        summary = build_into(repo_root, staged_dist, staged_marketplace, targets=targets)

        real_dist = repo_root / DIST_DIR
        real_dist.mkdir(parents=True, exist_ok=True)
        for target in targets:
            dst_target = real_dist / target
            if dst_target.exists():
                shutil.rmtree(dst_target)
            shutil.copytree(staged_dist / target, dst_target, copy_function=shutil.copy2)

        if "claude" in targets:
            real_mp = repo_root / MARKETPLACE_PATH
            real_mp.parent.mkdir(parents=True, exist_ok=True)
            shutil.copy2(staged_marketplace, real_mp)

    for target in targets:
        entries = summary[target]
        skill_count = sum(len(skills) for _, skills in entries)
        print(f"Built {target}: {len(entries)} plugins, {skill_count} skills")
        for plugin_name, skills in entries:
            print(f"  - {plugin_name}: {', '.join(skills) if skills else '(no skills)'}")
    return 0


def _collect_tree(root: Path) -> dict[Path, Path]:
    if not root.exists():
        return {}
    return {
        p.relative_to(root): p
        for p in sorted(root.rglob("*"))
        if p.is_file() and "__pycache__" not in p.parts
    }


def _exec_bit(path: Path) -> bool:
    return bool(path.stat().st_mode & stat.S_IXUSR)


def find_staleness(repo_root: Path) -> list[str]:
    """Build into a temporary dir and return descriptions of any differences vs repo."""
    diffs: list[str] = []
    with tempfile.TemporaryDirectory() as tmp:
        tmp_path = Path(tmp)
        staged_dist = tmp_path / "dist"
        staged_marketplace = tmp_path / "marketplace.json"
        build_into(repo_root, staged_dist, staged_marketplace, targets=VALID_TARGETS)

        for target in VALID_TARGETS:
            expected = _collect_tree(staged_dist / target)
            actual = _collect_tree(repo_root / DIST_DIR / target)
            all_rels = sorted(set(expected.keys()) | set(actual.keys()))
            for rel in all_rels:
                display = DIST_DIR / target / rel
                if rel not in actual:
                    diffs.append(f"+ {display} (missing in dist)")
                elif rel not in expected:
                    diffs.append(f"- {display} (stale/extra in dist)")
                else:
                    if not filecmp.cmp(expected[rel], actual[rel], shallow=False):
                        diffs.append(f"~ {display} (content differs)")
                    elif _exec_bit(expected[rel]) != _exec_bit(actual[rel]):
                        diffs.append(f"~ {display} (executable bit differs)")

        real_mp = repo_root / MARKETPLACE_PATH
        if not real_mp.is_file():
            diffs.append(f"+ {MARKETPLACE_PATH.as_posix()} (missing)")
        elif not filecmp.cmp(staged_marketplace, real_mp, shallow=False):
            diffs.append(f"~ {MARKETPLACE_PATH.as_posix()} (content differs)")

    return diffs


def cmd_check(repo_root: Path) -> int:
    diffs = find_staleness(repo_root)
    if diffs:
        print("Emitted artifacts are out of sync with plugins/src/:")
        for d in diffs:
            print(f"  {d}")
        print("Run `python3 tools/plugins/build_plugins.py build` to regenerate.")
        return 1
    print("OK: plugins/dist/ and .claude-plugin/marketplace.json match plugins/src/.")
    return 0


def _strip_unquoted_comment(value: str) -> str:
    return re.sub(r"(?:^|\s+)#.*$", "", value).strip()


def _unquote_yaml_scalar(value: str) -> str:
    value = value.strip()
    if len(value) >= 2 and value[0] == "'" and value[-1] == "'":
        return value[1:-1].replace("''", "'")
    if len(value) >= 2 and value[0] == '"' and value[-1] == '"':
        escapes = {
            "\\": "\\",
            '"': '"',
            "/": "/",
            "n": "\n",
            "r": "\r",
            "t": "\t",
        }
        return re.sub(r'\\([\\"/nrt])', lambda m: escapes[m.group(1)], value[1:-1])
    return _strip_unquoted_comment(value)


def _read_quoted_scalar(
    fm_lines: list[str], start_idx: int, rest: str, quote_char: str
) -> tuple[str, int]:
    text = rest
    pos = 1
    next_i = start_idx + 1
    while True:
        while pos < len(text):
            ch = text[pos]
            if quote_char == '"' and ch == "\\":
                pos += 2
                continue
            if quote_char == "'" and ch == "'" and pos + 1 < len(text) and text[pos + 1] == "'":
                pos += 2
                continue
            if ch == quote_char:
                return _unquote_yaml_scalar(text[: pos + 1]), next_i
            pos += 1
        if next_i < len(fm_lines) and (
            fm_lines[next_i].startswith((" ", "\t")) or not fm_lines[next_i].strip()
        ):
            line_text = fm_lines[next_i]
            next_i += 1
            if quote_char == '"' and pos > len(text):
                text = text[:-1] + line_text.lstrip()
                pos = len(text) - len(line_text.lstrip())
            elif line_text.strip():
                text += ("" if text.endswith("\n") else " ") + line_text.strip()
            else:
                text += "\n"
            continue
        return _unquote_yaml_scalar(text), next_i


def _read_plain_multiline(
    fm_lines: list[str], start_idx: int, rest: str
) -> tuple[str, int]:
    parts: list[str] = []
    first = _strip_unquoted_comment(rest)
    if first:
        parts.append(first)
    next_i = start_idx + 1
    while next_i < len(fm_lines):
        line = fm_lines[next_i]
        if not line.strip():
            next_i += 1
            continue
        if not line.startswith((" ", "\t")):
            break
        stripped = line.strip()
        if stripped.startswith("- ") or _YAML_KEY_RE.match(stripped):
            break
        cleaned = _strip_unquoted_comment(stripped)
        if cleaned:
            parts.append(cleaned)
        next_i += 1
    return " ".join(parts).strip(), next_i


def parse_skill_frontmatter(skill_md: Path) -> dict[str, str]:
    """Extract top-level scalar YAML frontmatter fields from SKILL.md."""
    lines = skill_md.read_text(encoding="utf-8").splitlines()
    if not lines or lines[0].strip() != "---":
        raise BuildError(f"{skill_md}: missing opening '---' YAML frontmatter")
    end_idx = None
    for idx in range(1, len(lines)):
        if lines[idx].strip() == "---":
            end_idx = idx
            break
    if end_idx is None:
        raise BuildError(f"{skill_md}: missing closing '---' YAML frontmatter")

    fm_lines = lines[1:end_idx]
    fields: dict[str, str] = {}
    i = 0
    while i < len(fm_lines):
        line = fm_lines[i]
        if not line.strip() or line.lstrip().startswith("#"):
            i += 1
            continue
        m = _YAML_KEY_RE.match(line)
        if not m:
            i += 1
            continue
        key, rest = m.group(1), m.group(2).strip()
        m_block = _BLOCK_SCALAR_RE.match(rest)
        if m_block:
            indicator = m_block.group(1)
            block: list[str] = []
            i += 1
            while i < len(fm_lines) and (
                fm_lines[i].startswith((" ", "\t")) or not fm_lines[i].strip()
            ):
                block.append(fm_lines[i].strip())
                i += 1
            joiner = " " if indicator == ">" else "\n"
            fields[key] = joiner.join(part for part in block if part).strip()
            continue
        if rest.startswith(('"', "'")):
            fields[key], i = _read_quoted_scalar(fm_lines, i, rest, rest[0])
            continue
        fields[key], i = _read_plain_multiline(fm_lines, i, rest)
    return fields


def run_static_checks(repo_root: Path) -> list[str]:
    """Run offline structural and content checks on emitted files."""
    errors: list[str] = []
    catalog, metas = load_catalog(repo_root)
    del catalog

    mp_path = repo_root / MARKETPLACE_PATH
    try:
        json.loads(mp_path.read_text(encoding="utf-8"))
    except Exception as exc:
        errors.append(f"{mp_path}: invalid JSON: {exc}")

    for target in VALID_TARGETS:
        for meta in metas:
            if target not in meta.get("targets", list(VALID_TARGETS)):
                continue
            plugin_dir = repo_root / DIST_DIR / target / meta["name"]
            manifest_path = (
                plugin_dir / ".claude-plugin" / "plugin.json"
                if target == "claude"
                else plugin_dir / "plugin.json"
            )
            if not manifest_path.is_file():
                errors.append(f"Missing manifest: {manifest_path}")
            else:
                try:
                    json.loads(manifest_path.read_text(encoding="utf-8"))
                except Exception as exc:
                    errors.append(f"{manifest_path}: invalid JSON: {exc}")

            skills_dir = plugin_dir / "skills"
            if skills_dir.is_dir():
                for skill_dir in sorted(d for d in skills_dir.iterdir() if d.is_dir()):
                    skill_md = skill_dir / "SKILL.md"
                    if not skill_md.is_file():
                        errors.append(f"Missing SKILL.md in {skill_dir}")
                        continue
                    try:
                        fm = parse_skill_frontmatter(skill_md)
                    except BuildError as exc:
                        errors.append(str(exc))
                        continue
                    fm_name = fm.get("name", "")
                    fm_desc = fm.get("description", "")
                    if fm_name != skill_dir.name:
                        errors.append(
                            f"{skill_md}: frontmatter name {fm_name!r} != directory {skill_dir.name!r}"
                        )
                    if not fm_desc:
                        errors.append(f"{skill_md}: missing or empty description")
                    elif len(fm_desc) > 1024:
                        errors.append(
                            f"{skill_md}: description length {len(fm_desc)} exceeds 1024 chars"
                        )

    dist_dir = repo_root / DIST_DIR
    for path in sorted(dist_dir.rglob("*")):
        if not path.is_file() or "__pycache__" in path.parts:
            continue
        raw = path.read_bytes()
        if b"{{@" in raw:
            errors.append(f"{path}: unexpanded template marker '{{{{@'")
        if path.is_relative_to(dist_dir / "antigravity") and b"CLAUDE_SKILL_DIR" in raw:
            errors.append(f"{path}: leftover CLAUDE_SKILL_DIR in antigravity output")

    return errors


def _find_cli(name: str) -> str | None:
    found = shutil.which(name)
    if found:
        return found
    candidate = Path.home() / ".local" / "bin" / name
    if candidate.is_file():
        return str(candidate)
    return None


def _run_cli(cmd: list[str], cwd: Path) -> tuple[bool, str]:
    proc = subprocess.run(
        cmd,
        cwd=cwd,
        stdout=subprocess.PIPE,
        stderr=subprocess.STDOUT,
        text=True,
    )
    return proc.returncode == 0, proc.stdout


def cmd_validate(repo_root: Path, strict: bool) -> int:
    diffs = find_staleness(repo_root)
    if diffs:
        print("FAIL: plugins/dist/ or .claude-plugin/marketplace.json is stale:")
        for d in diffs:
            print(f"  {d}")
        return 1

    static_errors = run_static_checks(repo_root)
    if static_errors:
        print("FAIL: static validation errors:")
        for err in static_errors:
            print(f"  - {err}")
        return 1

    claude_bin = _find_cli("claude")
    agy_bin = _find_cli("agy")
    if not claude_bin:
        print("FAIL: 'claude' CLI not found on PATH or ~/.local/bin", file=sys.stderr)
        return 1
    if not agy_bin:
        print("FAIL: 'agy' CLI not found on PATH or ~/.local/bin", file=sys.stderr)
        return 1

    _, metas = load_catalog(repo_root)
    failures: list[tuple[str, str]] = []

    mp_cmd = [claude_bin, "plugin", "validate"]
    if strict:
        mp_cmd.append("--strict")
    mp_cmd.append(".")
    ok, out = _run_cli(mp_cmd, repo_root)
    if ok:
        print("PASS: claude plugin validate .")
    else:
        failures.append(("claude plugin validate .", out))

    for meta in metas:
        targets = meta.get("targets", list(VALID_TARGETS))
        name = meta["name"]
        if "claude" in targets:
            rel = (DIST_DIR / "claude" / name).as_posix()
            cmd = [claude_bin, "plugin", "validate"]
            if strict:
                cmd.append("--strict")
            cmd.append(rel)
            ok, out = _run_cli(cmd, repo_root)
            if ok:
                print(f"PASS: claude plugin validate {rel}")
            else:
                failures.append((f"claude plugin validate {rel}", out))

        if "antigravity" in targets:
            rel = (DIST_DIR / "antigravity" / name).as_posix()
            cmd = [agy_bin, "plugin", "validate"]
            if strict:
                cmd.append("--strict")
            cmd.append(rel)
            ok, out = _run_cli(cmd, repo_root)
            if ok:
                print(f"PASS: agy plugin validate {rel}")
            else:
                failures.append((f"agy plugin validate {rel}", out))

    if failures:
        print("\nValidation failures:")
        for label, out in failures:
            print(f"=== {label} ===")
            print(out.rstrip())
        return 1

    print("All static checks and native validators passed.")
    return 0


def cmd_list(repo_root: Path) -> int:
    _, metas = load_catalog(repo_root)
    plugins_src = repo_root / SRC_DIR / "plugins"
    rows: list[tuple[str, str, str, str]] = []
    for meta in metas:
        name = meta["name"]
        version = str(meta.get("version", "-"))
        targets = ", ".join(meta.get("targets", list(VALID_TARGETS)))
        skills_dir = plugins_src / name / "skills"
        skills = (
            sorted(d.name for d in skills_dir.iterdir() if d.is_dir())
            if skills_dir.is_dir()
            else []
        )
        rows.append((name, version, targets, ", ".join(skills) or "-"))

    headers = ("Plugin", "Version", "Targets", "Skills")
    widths = [
        max([len(headers[i]), *(len(r[i]) for r in rows)])
        for i in range(4)
    ]
    fmt = "  ".join(f"{{:<{w}}}" for w in widths)
    print(fmt.format(*headers))
    print(fmt.format(*("-" * w for w in widths)))
    for row in rows:
        print(fmt.format(*row))
    return 0


def parse_args(argv: list[str] | None = None) -> argparse.Namespace:
    parser = argparse.ArgumentParser(
        description="Build and validate dual-target Claude Code and Antigravity plugins."
    )
    parser.add_argument(
        "--root",
        type=Path,
        default=REPO_ROOT,
        help="Repository root (default: the directory containing tools/plugins/).",
    )
    sub = parser.add_subparsers(dest="command", required=True)

    p_build = sub.add_parser(
        "build", help="Emit plugins/dist/ and .claude-plugin/marketplace.json."
    )
    p_build.add_argument(
        "--target",
        choices=VALID_TARGETS,
        help="Emit only one target (default: all targets).",
    )

    sub.add_parser(
        "check",
        help="Verify plugins/dist/ and marketplace.json are up to date with plugins/src/.",
    )

    p_val = sub.add_parser(
        "validate", help="Run check, static checks, and claude/agy native validators."
    )
    p_val.add_argument(
        "--strict",
        action="store_true",
        help="Pass --strict to claude and agy validators.",
    )

    sub.add_parser(
        "list", help="List plugins, versions, targets, and skills from plugins/src/catalog.json."
    )
    return parser.parse_args(argv)


def main(argv: list[str] | None = None) -> int:
    args = parse_args(argv)
    root = args.root.resolve()
    try:
        if args.command == "build":
            targets = (args.target,) if args.target else VALID_TARGETS
            return cmd_build(root, targets)
        if args.command == "check":
            return cmd_check(root)
        if args.command == "validate":
            return cmd_validate(root, strict=args.strict)
        if args.command == "list":
            return cmd_list(root)
    except (BuildError, TemplateError) as exc:
        print(f"Error: {exc}", file=sys.stderr)
        return 1
    return 1


if __name__ == "__main__":
    sys.exit(main())
