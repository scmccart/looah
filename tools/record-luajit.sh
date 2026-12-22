#!/usr/bin/env bash
# Records the LuaJIT conformance scripts' expected output from a pinned LuaJIT 2.1 (testing R1, add-luajit-extensions
# D1). CI doesn't run this: the output is committed, so tests need no LuaJIT binary (testing R4).
#
#   tests/conformance/luajit/**/*.lua -> *.luajit   a header line "-- LuaJIT <version>", then what the script prints;
#                                                   after an uncaught error, the stand-alone interpreter's first line
#                                                   of it ("luajit: chunk:line: message")
#
# Scripts run as tools/record-conformance.sh runs them under PUC-Rio: alone in an empty temporary directory, under the
# bare file name, with TZ from a "-- tz:" line (or UTC), LOOAH_CONFORMANCE=1, the ".files" fixtures copied in and the
# ".stdin" file as standard input. The runner (Conformance.cs) prefers a script's .luajit over its .puc, checks the
# header and strips it before comparing.
#
# The reference is vanilla LuaJIT built with default options from the v2.1 branch at commit
# b82d612fe6d4d9901e63cb9fb9d7ddd201b03180 (D-019), whose "-v" is "LuaJIT 2.1.1795877850 -- ...". Any other build is
# refused; in particular /usr/bin/luajit on Ubuntu is OpenResty's fork. Re-recording at a newer commit is a deliberate
# change: update PINNED here and re-record every .luajit file.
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
PINNED='LuaJIT 2.1.1795877850'
LUAJIT="${LUAJIT:-$HOME/.local/opt/luajit-2.1-b82d612/bin/luajit}"

[ -x "$LUAJIT" ] || { echo "no LuaJIT at $LUAJIT (set LUAJIT)" >&2; exit 1; }
version="$("$LUAJIT" -v 2>&1 | head -n 1)"
case "$version" in
  "$PINNED" | "$PINNED "*) ;;
  *) echo "$LUAJIT is \"$version\"; recording needs $PINNED" >&2; exit 1 ;;
esac

# run SCRIPT OUT: runs SCRIPT under LuaJIT and writes its output to OUT (no header).
run() {
  local script name tz work err stdin
  script="$(cd "$(dirname "$1")" && pwd)/$(basename "$1")"
  name="$(basename "$script")"
  tz="$(head -n 3 "$script" | sed -n 's/^-- tz:[[:space:]]*//p' | head -n 1)"
  work="$(mktemp -d)"
  err="$(mktemp)"
  if [ -d "${script%.lua}.files" ]; then cp -R "${script%.lua}.files/." "$work/"; fi
  stdin=/dev/null
  if [ -f "${script%.lua}.stdin" ]; then stdin="${script%.lua}.stdin"; fi
  cp "$script" "$work/$name"
  # argv[0] is "luajit", whatever LUAJIT's path, since the interpreter prefixes an uncaught error with it.
  (cd "$work" && env -u LUA_PATH -u LUA_CPATH -u LUA_INIT TZ="${tz:-UTC}" LOOAH_CONFORMANCE=1 \
      bash -c 'exec -a luajit "$0" "$@"' "$LUAJIT" "$name" < "$stdin" > "$2" 2> "$err") \
    || head -n 1 "$err" >> "$2"
  rm -rf "$work" "$err"
}

absolute() { echo "$(cd "$(dirname "$1")" && pwd)/$(basename "$1")"; }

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
    while IFS= read -r -d '' script; do scripts+=("$script"); done \
      < <(find "$root/tests/conformance" -path "$root/tests/conformance/luajit" -prune -o -name '*.files' -prune \
            -o -name '*.lua' -print0 | sort -z)
  fi
  out="$(mktemp)"
  differ=0
  for script in "${scripts[@]}"; do
    run "$script" "$out"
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
  run "$script" "$body"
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
