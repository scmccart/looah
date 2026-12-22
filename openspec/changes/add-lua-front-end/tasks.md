# Tasks

## 1. Shared contracts

- [ ] 1.1 Create `tests/Looah.Frontend.Tests` in `Looah.slnx`, able to run the same tests against the `net10.0` and `netstandard2.0` builds of the front end; verify one trivial test runs against both and CI picks the project up
- [ ] 1.2 Define `OpCode`, packed instruction encoding and decoding, `Proto`, `LuaConstant`, upvalue and debug-info types (design D3, D4), with operand invariants documented per opcode; verify `InstructionTests` round-trips every opcode at its operand limits and rejects values outside them
- [ ] 1.3 Define `CompileResult`, `LuaDiagnostic`, its kinds, the renderer and chunk-name shortening (D6); verify `DiagnosticTests` covers `=`, `@`, long and multi-line names against text recorded from PUC-Rio 5.1.5
- [ ] 1.4 Write the IR verifier as a test helper (D3); verify it rejects one hand-made bad prototype per invariant

## 2. Lexer

- [ ] 2.1 Implement `LuaNumber.TryParse` (D5); verify `NumberTests` matches .NET 10's parser on 1,000,000 random bit patterns, halfway cases and 700-digit inputs, and that both target builds agree bit for bit
- [ ] 2.2 Implement the byte lexer: names through a keyword-seeded table, strings, long strings, comments, numbers, positions (D1); verify `LexerTests` covers every scenario of `lua-syntax` for literals and `syntax-errors` for positions
- [ ] 2.3 Add `bench/Looah.Benchmarks` with the front-end benchmark from the spike's scripts, and compare the byte lexer with the spike's span lexer; record time and bytes in D-037

## 3. Parser

- [ ] 3.1 Implement the syntax tree and the parser for all of manual §8, with chains stored as lists (D2) and the 200-level limit; verify `ParserTests` covers each production, precedence and the ambiguous-call rule
- [ ] 3.2 Record PUC-Rio's messages for a corpus of at least 60 broken scripts with a script in `tools/`, committed as fixtures; verify `SyntaxErrorCorpusTests` matches every message exactly

## 4. Compiler

- [ ] 4.1 Compile expressions, locals, assignments, control flow and numeric and generic `for`, with constant folding as in PUC-Rio; verify IR snapshots and the IR verifier on each
- [ ] 4.2 Compile functions, closures, upvalue capture and closing, method calls, varargs, open results, tail calls and table constructors with `SetList`; verify IR snapshots, including more than 50 items and more than 256 constants
- [ ] 4.3 Enforce the local, upvalue, register, constant and jump limits; verify `LimitTests` against recorded PUC-Rio messages
- [ ] 4.4 Emit line and local-variable debug information; verify a snapshot of lines and variable ranges for nested scopes and shadowed names

## 5. Hardening

- [ ] 5.1 Compile the long-chain, deep-nesting and oversized-function cases on a 256 KB thread; verify `HostileSourceTests` passes with no crash
- [ ] 5.2 Fuzz with random bytes and with truncated and mutated corpus scripts from a fixed seed; verify 100,000 inputs give a result with no exception and every compiled prototype passes the verifier
- [ ] 5.3 Test concurrent and culture-varied compilation and move the front-end rows in `docs/architecture/enforcement.md` to "Checked"; verify `DeterminismTests` passes and `Looah.Generators` still builds without warnings
