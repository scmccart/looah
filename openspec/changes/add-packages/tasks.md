# Tasks

## 1. Packages
- [x] 1.1 Licence, `packaging/` with both packages, symbols in the assemblies. Verified by `tools/pack.sh`.
- [x] 1.2 `tests/PackageConsumer`, run from the packages under the JIT and NativeAOT. Verified by `tools/pack.sh`.

## 2. Publishing
- [x] 2.1 `tools/package-version.sh`. Verified by running it for a release and a preview.
- [x] 2.2 The `packages` job in `ci.yml`. Verified by CI on the pull request.
- [x] 2.3 The publishing jobs in `release.yml`. The preview path is verified by the first push to `main`; the nuget.org path by the first release.

## 3. Docs
- [x] 3.1 D-103, `docs/architecture`, `CLAUDE.md`. Verified by review.
