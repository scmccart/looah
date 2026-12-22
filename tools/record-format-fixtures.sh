#!/usr/bin/env bash
# Records string.format's number fixtures from PUC-Rio Lua 5.1.5 on glibc (testing R1, add-string-library D7). CI
# doesn't run this: the output is committed, so tests need no Lua binary (testing R4).
#
#   tests/Looah.StdLib.Tests/Fixtures/Format/FormatDigests.txt   digests of %.Ne, %.Nf and %.Ng per value
#   tests/Looah.StdLib.Tests/Fixtures/Format/FormatText.txt      the full text for a few values
#
# Usage: tools/record-format-fixtures.sh   (needs lua5.1 on PATH, e.g. Ubuntu's lua5.1 package)
set -euo pipefail
root="$(cd "$(dirname "$0")/.." && pwd)"
fixtures="$root/tests/Looah.StdLib.Tests/Fixtures/Format"
lua5.1 -v 2>&1 | grep -q 'Lua 5.1.5' || { echo "lua5.1 must be PUC-Rio Lua 5.1.5" >&2; exit 1; }
mkdir -p "$fixtures"
lua5.1 "$root/tools/record-format-numbers.lua" "$fixtures"
