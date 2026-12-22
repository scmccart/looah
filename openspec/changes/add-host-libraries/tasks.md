# Tasks

## 1. Shared contracts

- [ ] 1.1 Add the ports `ILuaFileSystem`, `ILuaEnvironment`, `ILuaProcess`, `LuaIoResult`, `LuaFileMode` and `LuaIoOptions` to StdLib (design D1, D4); verify they build and each fits in a ten-line test fake
- [ ] 1.2 Add `LuaEngine : IDisposable`, `LuaEngine.Own(IDisposable)` and `LuaExitException`, which protected calls pass through, to the Runtime (D6, D7); verify `EngineTests`: owned resources are disposed once, in reverse order, and an exit exception thrown inside nested `pcall`, `xpcall` and a coroutine reaches the host with its code

## 2. Paths and adapters

- [ ] 2.1 Implement `LuaPath.TryNormalize` and `LuaPath.IsWithin` (D2); verify `PathPolicyTests` with every escape in the file-access spec, the device names in every case with and without extensions, trailing dots and spaces, mixed separators and `..` that stays inside, run on Linux and Windows in CI
- [ ] 2.2 Implement `LuaMemoryFileSystem` and `LuaFileSystems.ReadOnly` (D3); verify `MemoryFileSystemTests` and the read-only scenario
- [ ] 2.3 Implement `LuaFolder` in `Host/` with link resolution and error mapping (D3); verify `FolderEscapeTests` in a temporary directory: a symbolic link and (on Windows) a junction pointing outside are refused for open, create, remove and rename, a link staying inside works, and each `IOException` kind maps to its error number and text
- [ ] 2.4 Implement `SystemEnvironment` and `SystemProcess` in `Host/` (D3); verify a test that runs `echo` through `Execute` and reads a variable it set, and that no file outside `Host/` references them except `docs/embedding.md`'s sample

## 3. io

- [ ] 3.1 Implement `io.open`, handles with their metatable, `close`, `type`, `tostring`, modes and the open-file limit (D4, D6); verify recorded `tests/conformance/io/open.lua` (run by the recorder in a temporary directory), the closed-file scenarios and `Too many open files`
- [ ] 3.2 Implement `read` with every format, `lines`, `seek` and `setvbuf`; verify recorded `read.lua` and `lines.lua`, including `*n` on the inputs `fscanf` accepts and rejects
- [ ] 3.3 Implement `write`, `flush`, the quota, standard files on the engine's output, the input stream and the error output (D4); verify recorded `write.lua`, the interleaving and quota scenarios, and the Windows line-ending scenario in CI's Windows job
- [ ] 3.4 Implement `io.input`, `io.output`, `io.tmpfile` and disposal through `Own` (D4, D6); verify recorded `default-files.lua` and the disposed-engine scenario

## 4. os

- [ ] 4.1 Implement the clock piece: `time`, `date`, `difftime`, `clock` and `setlocale` (D5); verify recorded `tests/conformance/os/time.lua` and `date.lua`, recorded under `TZ=UTC` and `TZ=America/New_York` across both 2026 transitions, with `FakeTimeProvider` set to the same instants
- [ ] 4.2 Implement the file, environment and process pieces (D5, D7); verify recorded `files.lua`, the allow-list scenario and the `os.exit` scenarios

## 5. Sandbox and proof

- [ ] 5.1 Extend `ReachabilityTests` with one case per library and piece, each listing exactly what it adds; verify a safe-set engine still has no `io` or `os`, and the opt-in spec scenarios
- [ ] 5.2 Run the io and os corpus under the NativeAOT harness against an in-memory file system and a fake clock; verify the same output as the JIT and no trim or AOT warnings
- [ ] 5.3 Document each port, the path rules, link handling and its race (open questions 1 and 2), and the `os` pieces in `docs/embedding.md`; update host-ports.md's illustrative names and move host-ports R6 to "Checked" in enforcement.md; verify the samples run as tests
