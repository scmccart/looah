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

## Value representation (`spike-value-representation`)

### D-006 Test projects set `OutputType` themselves
- **Decided:** removed the `IsTestProject` → `OutputType Exe` condition from `spikes/Directory.Build.props`; each test csproj sets `<OutputType>Exe</OutputType>` (and `<Using Include="Xunit" />`).
- **Alternatives:** keep the condition (it never fires: `Directory.Build.props` is evaluated before the csproj sets `IsTestProject`); move it to `Directory.Build.targets`.
- **Evidence:** the values test project failed with "must be executable" until the csproj set it.
- **Revisit if:** there are enough test projects that a `.targets` file pays for itself.

### D-007 AOT measured with a Stopwatch harness, JIT with BenchmarkDotNet
- **Decided:** `Values.AotHarness` (a `PublishAot` console app: 5 warm-ups, median of 31 runs, allocation and gen0 counts, combined checksum) runs the same workloads published as NativeAOT; JIT figures come from BenchmarkDotNet.
- **Alternatives:** BenchmarkDotNet's NativeAOT toolchain (rebuilds per benchmark, slow, and fragile on Windows without vswhere on PATH).
- **Evidence:** NativeAOT medians land within a few percent of BenchmarkDotNet's tier-1 JIT figures (`RESULTS.md`, AOT). The harness's own JIT run doesn't reach tier-1 and is not used.
- **Revisit if:** a later spike needs AOT error bars; then use BenchmarkDotNet's NativeAOT job for that one benchmark.

### D-008 String representations benchmarked apart from layouts
- **Decided:** layouts are compared with .NET strings as the reference payload; string representations are compared on their own (`StringOps<TStr>`).
- **Alternatives:** a full cross product (4 × 5 combinations, mostly redundant: the layout stores a string reference the same way whatever it points to).
- **Evidence:** the layout synthetic workload's allocation is the same for A–C (1.34 MB), all of it strings.
- **Revisit if:** a layout ever stores string bytes inline.

### D-009 Value layout: C (16-byte NaN-boxed, `default` is nil), B as fallback
- **Decided:** `{object? Ref; ulong Bits}`, scalars NaN-boxed and XOR-keyed so all-zero bits decode to nil.
- **Alternatives:** A (16 B, sentinel objects as tags: pays a GC write barrier on every number store); B (24 B, explicit tag: same store cost as C, fastest arithmetic, 50% larger); D (8 B, boxed: allocates on arithmetic, +24% time and +62% allocation on the workload).
- **Evidence:** `spikes/value-representation/RESULTS.md`: micro tables (JIT and AOT), `CORINFO_HELP_ASSIGN_REF` in A's disassembly and not in B's or C's, synthetic workload. A, B and C tie on the synthetic workload, so the call rests on the store barrier and size.
- **Revisit if:** the interpreter-dispatch spike measures C's decode as a real cost in the dispatch loop (then B), or if 5.4 integers come into scope (C's `IsNumber` would need a `Ref` check).

### D-010 Strings: bytes, interned up to ~40 bytes
- **Decided:** Lua strings are byte strings; short ones (≤ ~40 bytes) are interned (reference equality, cached hash), long ones are uninterned with a lazily cached hash.
- **Alternatives:** UTF-16 `string` (inaccurate: `#"é" == 1`); Latin-1 in `string` (accurate and fastest at concat, but uncached hashes 16× slower than interned and allocating); intern everything (one-off long strings would grow the table).
- **Evidence:** `LuaStringTests` accuracy gate; string micro and workload tables (interned: 23 KB allocated and zero gen0 collections against 1.75–3.4 MB for the others).
- **Revisit if:** the table-layout or interop spikes find the intern lookup on concat or on .NET → Lua conversion on a hot path.
