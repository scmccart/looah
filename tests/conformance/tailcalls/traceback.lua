-- needs: debug
-- Tracebacks through tail calls (tail-call spike, design D5): PUC-Rio prints one "(tail call)" line per tail call.
local function c() error("boom") end
local function b() return c() end
local function a() return b() end
local function top() a() end
print(select(2, xpcall(top, debug.traceback)))
