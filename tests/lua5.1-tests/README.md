# The official Lua 5.1 test suite

The files of `lua5.1-tests.tar.gz`, byte for byte as distributed. **Never edit them** (testing R3).

- **Source:** https://www.lua.org/tests/lua5.1-tests.tar.gz, downloaded 2026-12-22.
- **SHA-256 of the archive:** `49e4ca6561f82ea605908c5041ab5fad66ed9930fa0686675bd51b02767f18ad`
- **Licence:** Lua's MIT licence, in `LICENSE`, copied from https://www.lua.org/license.html. The distribution page says all its files are under it.

Three files here aren't from the archive: this one, `LICENSE` and `SHA256SUMS`. The archive also has an empty directory, `libs/P1`, which git can't hold; the runner creates it.

- `SHA256SUMS` lists every file from the archive. `SuiteManifestTests` fails if one is changed, missing or added. `sha256sum -c SHA256SUMS` checks it by hand.
- `OfficialSuiteTests` runs the files. What it skips, and why, is in `tests/Looah.Conformance.Tests/official-skips.txt`.
- `README` is the suite's own.
