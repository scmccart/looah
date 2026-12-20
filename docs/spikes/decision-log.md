# Spike decision log

Decisions taken while running the M0 spikes (`openspec/changes/spike-*`) without the maintainer in the loop. Each entry: what was decided, the alternatives, the evidence, and when to revisit. Newest last. Results files (`spikes/*/RESULTS*.md`) hold the full numbers.

## Process

### D-001 Run spikes sequentially in dependency order
- **Decided:** values → generated marshalers → interpreter dispatch (mini-vm) → table layout → interop calls and coroutines → interop type coverage → tiered IL compiler → build-time compiler. One squash-merged PR per spike.
- **Alternatives:** parallel worktrees with subagents (faster, more tokens, benchmarks competing for CPU).
- **Evidence:** maintainer chose the default (2026-12-20).
- **Revisit if:** a spike blocks for long on something external.

### D-002 Spike PRs use non-releasable commit types
- **Decided:** spike PRs are titled `test(<scope>): …` or `chore(<scope>): …`, not `perf`/`feat`/`fix` as the proposals' follow-ups suggested.
- **Alternatives:** `perf(...)`, which would make release-please open a `0.1.0` release PR for throwaway code.
- **Evidence:** `release-please-config.json` changelog sections; `perf` is a releasable type.
- **Revisit if:** spike code ever becomes product code (it shouldn't).

### D-003 Benchmark depth
- **Decided:** BenchmarkDotNet `ShortRun` for exploratory comparisons; default (full) jobs only for the benchmarks that decide a recommendation. Machine and runtime recorded in each results file.
- **Alternatives:** full runs everywhere (hours of CPU on the maintainer's machine).
- **Evidence:** maintainer chose the default.
- **Revisit if:** a deciding result is within noise of the runner-up; then rerun it with a full job.

### D-004 Shared spike build settings and CI
- **Decided:** `global.json` pins SDK 10.0.405 (roll forward within 10.0 feature bands) and selects Microsoft.Testing.Platform for `dotnet test`. `spikes/Directory.Build.props` (warnings as errors, not packable) and `spikes/Directory.Packages.props` (central versions) are shared by every spike. `.github/workflows/spikes.yml` builds and tests every `spikes/*/Spike.slnx`; benchmarks are not run in CI.
- **Alternatives:** per-spike package versions (drift between spikes); running benchmarks in CI (noisy shared runners).
- **Evidence:** xUnit v3 docs: MTP for `dotnet test` on SDK 10 is selected through `global.json`; `xunit.v3.mtp-v2` targets MTP v2.
- **Revisit if:** product projects arrive (they get their own props and CI).

### D-005 Changes stay unarchived until reviewed
- **Decided:** spike changes are applied and landed but not archived; the maintainer archives after reading the results.
- **Evidence:** maintainer chose the default.
