#!/usr/bin/env bash
# Records the LuaJIT conformance scripts' expected output from a pinned LuaJIT 2.1 (testing R1, add-luajit-extensions
# D1). CI doesn't run this: the output is committed, so tests need no LuaJIT binary (testing R4).
#
#   tests/conformance/luajit/**/*.lua -> *.luajit   a header line "-- LuaJIT <version>", then what the script prints;
#                                                   after an uncaught error, the stand-alone interpreter's first line
#                                                   of it ("luajit: chunk:line: message")
#
# Scripts run as tools/record-conformance.sh runs them under PUC-Rio, which tools/conformance-run.sh describes. The tests
# (tests/Shared/Recording.cs) prefer a script's .luajit over its .puc, check the header and strip it before comparing.
#
# The reference is vanilla LuaJIT built with default options from the v2.1 branch at commit
# b82d612fe6d4d9901e63cb9fb9d7ddd201b03180 (D-019), whose "-v" is "LuaJIT 2.1.1795877850 -- ...". Any other build is
# refused; in particular /usr/bin/luajit on Ubuntu is OpenResty's fork. Re-recording at a newer commit is a deliberate
# change: update PINNED here and Recording.LuaJitVersion, and re-record every .luajit file.
#
# Usage: tools/record-luajit.sh [script.lua ...]   records the given scripts (under luajit/, or outside the corpus, such
#                                                  as tests/Looah.Conformance.Tests/Fixtures), or all luajit/ scripts
#        tools/record-luajit.sh --syntax-errors [script.lua ...]
#                                                  records the front end's syntax-error corpus entries that follow
#                                                  LuaJIT (the given ones, or every one with a .luajit) into .luajit
#        tools/record-luajit.sh --diff [script.lua ...]
#                                                  runs the PUC-Rio corpus (every script outside luajit/, or the given
#                                                  ones) under LuaJIT and lists those whose output differs from their
#                                                  .puc, with a diff; writes nothing; exits 1 if any differs
# LUAJIT names the binary (default $HOME/.local/opt/luajit-2.1-b82d612/bin/luajit).
set -euo pipefail
root="$(cd "$(dirname "$0")/.." && pwd)"
. "$root/tools/conformance-run.sh"
PINNED='LuaJIT 2.1.1795877850'
LUAJIT="${LUAJIT:-$HOME/.local/opt/luajit-2.1-b82d612/bin/luajit}"

[ -x "$LUAJIT" ] || { echo "no LuaJIT at $LUAJIT (set LUAJIT)" >&2; exit 1; }
version="$("$LUAJIT" -v 2>&1 | head -n 1)"
case "$version" in
  "$PINNED" | "$PINNED "*) ;;
  *) echo "$LUAJIT is \"$version\"; recording needs $PINNED" >&2; exit 1 ;;
esac

if [ "${1:-}" = "--syntax-errors" ]; then
  # The front end's syntax-error corpus entries that follow LuaJIT (add-luajit-extensions D2, D3): the given scripts,
  # or every entry that already has a .luajit. Each .luajit is the header line, then loadstring(source, "=input")'s
  # message. tools/record-frontend-fixtures.sh records the others from PUC-Rio, and leaves these alone.
  shift
  corpus="$root/tests/Looah.Frontend.Tests/Fixtures/SyntaxErrors"
  scripts=()
  if [ "$#" -gt 0 ]; then
    for script in "$@"; do scripts+=("$(absolute "$script")"); done
  else
    for recorded in "$corpus"/*.luajit; do scripts+=("${recorded%.luajit}.lua"); done
  fi
  for script in "${scripts[@]}"; do
    case "$script" in
      "$corpus/"*.lua) ;;
      *) echo "$script is not in $corpus" >&2; exit 1 ;;
    esac
    rm -f "${script%.lua}.puc"
  done
  env -u LUA_PATH -u LUA_CPATH -u LUA_INIT "$LUAJIT" "$root/tools/record-luajit-syntax-errors.lua" "-- $PINNED" "${scripts[@]}"
  echo "recorded ${#scripts[@]} syntax errors"
  exit
fi

if [ "${1:-}" = "--diff" ]; then
  shift
  scripts=()
  if [ "$#" -gt 0 ]; then
    for script in "$@"; do scripts+=("$(absolute "$script")"); done
  else
    while IFS= read -r -d '' script; do scripts+=("$script"); done < <(puc_scripts)
  fi
  out="$(mktemp)"
  differ=0
  for script in "${scripts[@]}"; do
    run_script luajit "$LUAJIT" "$script" "$out"
    # The stand-alone interpreters name themselves in an uncaught error's line; nothing else is normalised.
    sed -i 's/^luajit: /lua5.1: /' "$out"
    if ! cmp -s "${script%.lua}.puc" "$out"; then
      differ=$((differ + 1))
      echo "=== ${script#"$root/"}"
      diff "${script%.lua}.puc" "$out" | head -n 40 || true
    fi
  done
  rm -f "$out"
  echo "${#scripts[@]} scripts, $differ differ from PUC-Rio under $PINNED"
  [ "$differ" -eq 0 ]
  exit
fi

record() {
  local script body
  script="$(absolute "$1")"
  # The PUC-Rio corpus is recorded from PUC-Rio; scripts elsewhere (the runner's own fixtures) may be recorded here.
  case "$script" in
    "$root/tests/conformance/luajit/"*) ;;
    "$root/tests/conformance/"*)
      echo "$1 is outside tests/conformance/luajit/; record it with tools/record-conformance.sh" >&2; exit 1 ;;
  esac
  body="$(mktemp)"
  run_script luajit "$LUAJIT" "$script" "$body"
  { echo "-- $PINNED"; cat "$body"; } > "${script%.lua}.luajit"
  rm -f "$body"
}

count=0
if [ "$#" -gt 0 ]; then
  for script in "$@"; do record "$script"; count=$((count + 1)); done
else
  while IFS= read -r -d '' script; do
    record "$script"
    count=$((count + 1))
  done < <(find "$root/tests/conformance/luajit" -name '*.files' -prune -o -name '*.lua' -print0 | sort -z)
fi
echo "recorded $count scripts"
