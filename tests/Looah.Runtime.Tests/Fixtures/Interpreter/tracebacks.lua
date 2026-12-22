-- Tracebacks and generic for (add-interpreter, lua-errors).
-- Expected output recorded from PUC-Rio Lua 5.1.5: lua5.1 tracebacks.lua > tracebacks.puc
-- PUC-Rio's debug.traceback is used there; the tests supply a 'traceback' global with the same output.
local traceback = debug and debug.traceback or traceback

local function level3() error("deep") end
local function level2() level3() end
function level1() level2() end
print(xpcall(level1, traceback))

-- Errors from the interpreter, not error()
local t = {}
local function bad() return t.x.y end
print(xpcall(bad, traceback))

-- Tail calls leave "(tail call)" levels
local function tailed() error("in tail") end
local function caller() return tailed() end
print(xpcall(function() caller() end, traceback))

-- Through pcall
print(xpcall(function() pcall(error) local ok = pcall(function() error(traceback("inner", 1)) end) error("outer") end, traceback))
print(select(2, pcall(function() local ok, e = pcall(function() error(traceback("x")) end) error(e, 0) end)))

-- Deep recursion is truncated to the first 11 and last 10 levels
local function rec(n) if n == 0 then error("bottom") end rec(n - 1) end
print(xpcall(function() rec(30) end, traceback))
local function rec2(n) if n == 0 then error("short") end rec2(n - 1) end
print(xpcall(function() rec2(7) end, traceback))
print(xpcall(function() rec2(18) end, traceback))
print(xpcall(function() rec2(19) end, traceback))

-- Methods and fields name their functions
local obj = {}
function obj:method() error("m") end
function obj.field() obj:method() end
print(xpcall(function() obj.field() end, traceback))

-- Metamethods have no name
local mt = setmetatable({}, {__index = function(t, k) error("idx") end})
print(xpcall(function() return mt.x end, traceback))

-- Generic for, with a Lua iterator and a .NET one
local function range(n)
  local i = 0
  return function() i = i + 1 if i <= n then return i end end
end
local s = 0
for i in range(5) do s = s + i end
print(s)
local keys = 0
for k, v in pairs({a = 1, b = 2, c = 3}) do keys = keys + v end
print(keys)
for i, v in ipairs({10, 20, 30}) do s = s + i * v end
print(s)
local function stateful(t, i) i = i + 1 if t[i] then return i, t[i] end end
for i, v in stateful, {5, 6}, 0 do print(i, v) end
print(xpcall(function() for i in range(2) do error("in loop") end end, traceback))
local function iterr() error("iterator failed") end
print(xpcall(function() for x in iterr do end end, traceback))
print(pcall(function() for k in next, {} do end return "empty ok" end))
