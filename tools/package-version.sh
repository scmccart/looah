#!/usr/bin/env bash
# Prints the version of the packages.
#
#   tools/package-version.sh release    the version in Directory.Build.props
#   tools/package-version.sh preview N  the Nth preview of the patch after it, such as 0.1.1-preview.42 after 0.1.0
#
# A preview is thus newer than the last release and older than the next, whichever number that gets.
set -euo pipefail

props="$(dirname "$0")/../Directory.Build.props"
version="$(sed -nE 's|.*<Version>([0-9]+\.[0-9]+\.[0-9]+)</Version>.*|\1|p' "$props")"
if [[ -z "$version" ]]; then
  echo "No <Version>X.Y.Z</Version> in $props" >&2
  exit 1
fi

case "${1:-}" in
  release) echo "$version" ;;
  preview)
    number="${2:-}"
    if [[ ! "$number" =~ ^[0-9]+$ ]]; then
      echo "preview needs a number" >&2
      exit 2
    fi
    echo "${version%.*}.$((${version##*.} + 1))-preview.$number"
    ;;
  *)
    echo "usage: $0 release | preview N" >&2
    exit 2
    ;;
esac
