# Sourced by record-conformance.sh and record-luajit.sh, so both run the conformance scripts the same way. Needs $root,
# the repository.

absolute() { echo "$(cd "$(dirname "$1")" && pwd)/$(basename "$1")"; }

# puc_scripts: the scripts recorded from PUC-Rio, NUL-separated: all but tests/conformance/luajit/, which is recorded
# from LuaJIT (add-luajit-extensions D1), and the fixtures under ".files".
puc_scripts() {
  find "$root/tests/conformance" -path "$root/tests/conformance/luajit" -prune -o -name '*.files' -prune \
    -o -name '*.lua' -print0 | sort -z
}

# run_script NAME BINARY SCRIPT OUT: runs SCRIPT, an absolute path, and writes what it prints to OUT, then the first line
# of an uncaught error, if any. NAME is argv[0], whatever BINARY's path, since the interpreter prefixes that error with it.
#
# The script runs alone in an empty temporary directory (so io and os scripts touch nothing in the repository, and start
# from the empty file system the runner gives them), under the bare file name as its chunk name. The environment matches
# the runner's ports (Conformance.HostLibraries): TZ is the zone of a "-- tz: Zone/Name" line among the first three lines,
# or UTC, LOOAH_CONFORMANCE=1 is set, and the interpreter's own variables are unset. Fixtures
# (add-debug-and-package-libraries 3.1): the contents of a directory beside the script named after it with ".files"
# (package/require.files/ for package/require.lua) are copied into the directory first, as the runner puts them in its
# file system, and so are not scripts themselves; standard input is the file named after the script with ".stdin", or
# empty.
run_script() {
  local script="$3" name tz work err stdin=/dev/null
  name="$(basename "$script")"
  tz="$(head -n 3 "$script" | sed -n 's/^-- tz:[[:space:]]*//p' | head -n 1)"
  work="$(mktemp -d)"
  err="$(mktemp)"
  if [ -d "${script%.lua}.files" ]; then cp -R "${script%.lua}.files/." "$work/"; fi
  if [ -f "${script%.lua}.stdin" ]; then stdin="${script%.lua}.stdin"; fi
  cp "$script" "$work/$name"
  (cd "$work" && env -u LUA_PATH -u LUA_CPATH -u LUA_INIT TZ="${tz:-UTC}" LOOAH_CONFORMANCE=1 \
      bash -c 'exec -a "$0" "$@"' "$1" "$2" "$name" < "$stdin" > "$4" 2> "$err") \
    || head -n 1 "$err" >> "$4"
  rm -rf "$work" "$err"
}
