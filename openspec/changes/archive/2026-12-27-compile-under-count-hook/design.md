# Design

## Context

The hooked loop takes one from `LuaThread.HookCountdown` before each instruction, and runs the hook when it reaches 0 (D-075). Work that .NET does for a script comes out of the same countdown (`CountSteps`), and coroutines share it. A test and the JMP after it are one instruction there, as in PUC-Rio.

## Goals / Non-Goals

**Goals:** compiled code under a count hook; each event before the same instruction as in the interpreter, with the same stack and pc; no cost for code without a hook; no allocation.

**Non-Goals:** call, return and line events in compiled code.

## Decisions

### D1. A second form of the code
A function has a slot for code that counts beside the one for code that doesn't. The emitter makes either from the same instructions, and the loop and the call helpers take the one for the thread's hook. One form that tests for a hook would slow down everybody.

### D2. Segments pay ahead
A function is divided into segments, which run from their first instruction to their last without a jump in or out. At its start a segment of n instructions compares the countdown with n:

- **More than n are left:** no event can come in it. It takes n, and runs.
- **Otherwise** it saves its pc and leaves with `CompiledResult.Due`. All the compiled frames return to the loop, which interprets the frame on top. The loop runs the hook where it is due, and enters compiled code again at the next call or jump back.

### D3. The countdown is exact wherever anyone can look
Within a segment the countdown is ahead of what has run. So whatever can call, throw, charge memory or leave must find it exact:

- **An instruction that always calls such a helper** (CALL, NEWTABLE, CONCAT, …) is the last of its segment.
- **A slow path in the middle of a segment** gives back what the rest of the segment has paid, calls the helper, and pays the rest again before it goes on. That can also find that an event is due.
- **A frame saved in the middle of a segment** pays for the rest when it is entered there.
- **SETTABLE** by a key that isn't constant has a narrower fast path: a slot of the array part. Another store may charge memory, whose measurement comes out of the countdown.

**Alternative:** a segment per instruction that can leave. Nearly every one can, so each would touch the countdown.

### D4. Jumps count as in the hooked loop
Tests take the JMP after them, which isn't an instruction then. The places that save where a test leads save the jump's target.

### D5. The hooked loop enters compiled code
`HooksOn` counts what is hot and enters code that counts, if the thread's hook has count events and no others at that moment. A hook can change it, and compiled code that is running doesn't look, so `SetHook` makes the running loops leave when count events stop being the only ones, or become so. There is no new form of the loop, which would add its size to every NativeAOT program. After `Due`, the loop doesn't try to enter at the same place again.

## Risks / Trade-offs

- **An event at the wrong instruction** → a test runs the conformance corpus with a hook every few instructions, in both tiers, and compares the innermost frames at each event.
- **Twice the compiled code** for functions that run with and without a hook → both count against the limit.
- **More blocks in the .NET method,** so the longest functions that compile are shorter with a hook.
- **A hook every few instructions** leaves compiled code at once each time → up to 1.2 times the interpreter's time below about 20 instructions (D-101), which the docs tell hosts.
