#!/usr/bin/env bash
# Records LuaJIT 2.1's math.random sequences, which looah's generator reproduces (testing R1, add-table-and-math-libraries
# D5). CI doesn't run this: the output is committed, so tests need no Lua binary (testing R4).
#
#   tests/Looah.StdLib.Tests/Fixtures/Random/LuaJitRandom.txt   1,000 values and some ranges, unseeded and per seed
#
# Usage: tools/record-luajit-random.sh   (needs luajit on PATH, e.g. Ubuntu's luajit package)
set -euo pipefail
root="$(cd "$(dirname "$0")/.." && pwd)"
fixtures="$root/tests/Looah.StdLib.Tests/Fixtures/Random"
luajit -v 2>&1 | grep -q '^LuaJIT 2\.1' || { echo "luajit must be LuaJIT 2.1" >&2; exit 1; }
mkdir -p "$fixtures"
luajit "$root/tools/record-luajit-random.lua" > "$fixtures/LuaJitRandom.txt"
