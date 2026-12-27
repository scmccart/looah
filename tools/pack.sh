#!/usr/bin/env bash
# Makes the NuGet packages in artifacts/packages, then checks them as a project that installs them does.
#
#   tools/pack.sh VERSION
#
# The check builds tests/PackageConsumer against the packages alone, and runs it both under the JIT and as a NativeAOT
# binary. It needs what NativeAOT does (clang) and nuget.org for ILCompiler.
set -euo pipefail

if [[ $# -ne 1 ]]; then
  echo "usage: $0 VERSION" >&2
  exit 2
fi

root="$(cd "$(dirname "$0")/.." && pwd)"
version="$1"
folder="$root/artifacts/packages"
mkdir -p "$folder"
rm -f "$folder"/Looah.*.nupkg

for package in Looah Looah.IlTier; do
  dotnet pack "$root/packaging/$package" -c Release -o "$folder" -p:Version="$version" -p:ContinuousIntegrationBuild=true
done

# A copy outside the repository, so that none of its build files apply, with a package folder of its own, so that a
# package of the same version from an earlier run isn't used.
work="$(mktemp -d)"
trap 'rm -rf "$work"' EXIT
cp -r "$root/tests/PackageConsumer" "$work/consumer"
cp "$root/global.json" "$work/"
export LOOAH_PACKAGES="$folder"
options=(-c Release -p:LooahVersion="$version" -p:RestorePackagesPath="$work/packages")

dotnet run --project "$work/consumer" "${options[@]}"
dotnet publish "$work/consumer" "${options[@]}" --use-current-runtime -p:PublishAot=true -o "$work/aot"
"$work/aot/PackageConsumer"

echo "Packages in $folder:"
ls -l "$folder"
