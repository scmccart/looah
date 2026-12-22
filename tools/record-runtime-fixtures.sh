#!/usr/bin/env bash
# Records the runtime's reference fixtures from PUC-Rio Lua 5.1.5 (testing R1). CI doesn't run this: the output is
# committed, so tests need no Lua binary (testing R4).
#
#   Fixtures/NumberFormat.txt   tostring of numbers (%.14g)
#   Fixtures/ToNumber.txt       tonumber of strings
#
# Usage: tools/record-runtime-fixtures.sh   (needs lua5.1 on PATH, e.g. Ubuntu's lua5.1 package)
set -euo pipefail
root="$(cd "$(dirname "$0")/.." && pwd)"
fixtures="$root/tests/Looah.Runtime.Tests/Fixtures"
lua5.1 -v 2>&1 | grep -q 'Lua 5.1.5' || { echo "lua5.1 must be PUC-Rio Lua 5.1.5" >&2; exit 1; }
mkdir -p "$fixtures"
lua5.1 "$root/tools/record-number-text.lua" "$fixtures"
