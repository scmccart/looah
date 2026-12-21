-- oracle: traceback only. Tracebacks through tail calls (tail-call spike, design D5): PUC-Rio prints one
-- "(tail call)" line per tail call. mini-vm has no debug library; its host-reported traceback is checked for
-- the same frames and markers by TailCallTests.
local function c() error("boom") end
local function b() return c() end
local function a() return b() end
local function top() a() end
print(select(2, xpcall(top, debug.traceback)))
