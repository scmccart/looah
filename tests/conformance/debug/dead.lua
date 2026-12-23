-- needs: debug
-- A coroutine an error ended keeps its stack: tracebacks, getinfo, getlocal and setlocal read it, and resuming it fails
-- as for any dead coroutine.
-- Prints its arguments, with tables and functions shown by type, since their addresses vary.
local function out(...)
  local t = {}
  for i = 1, select("#", ...) do
    local v = select(i, ...)
    t[i] = (type(v) == "table" or type(v) == "function") and type(v) or tostring(v)
  end
  print(table.concat(t, "\t"))
end
local function fail(n)
  local here = n * 2
  if n == 0 then error("failed", 0) end
  fail(n - 1)
end
local function body(x)
  local first = x
  fail(x)
end

local co = coroutine.create(body)
out(coroutine.resume(co, 2))
out(coroutine.status(co))
out(debug.traceback(co))
out(debug.traceback(co, "message"))
out(debug.traceback(co, "message", 1))
out(debug.traceback(co, "message", 5))
out(debug.traceback(co, "message", 6))
for level = 0, 5 do
  local info = debug.getinfo(co, level, "nSlf")
  if info then
    out(level, info.name, info.namewhat, info.what, info.currentline, info.func == error, info.func == fail, info.func == body)
  else
    out(level, info)
  end
end
out(debug.getlocal(co, 0, 1))
for level = 1, 4 do
  for i = 1, 3 do out(level, i, debug.getlocal(co, level, i)) end
end
out(debug.setlocal(co, 4, 2, "changed"))
out(debug.getlocal(co, 4, 2))
out(pcall(debug.getlocal, co, 5, 1))

-- Resuming it changes nothing.
out(coroutine.resume(co))
out(coroutine.resume(co, 1, 2, 3))
out(coroutine.status(co))
out(debug.traceback(co))
out(debug.getlocal(co, 4, 2))

-- Errors that no function raised, through a pcall that caught another, after a yield, in a metamethod, in tail calls.
local function report(f, ...)
  local co = coroutine.create(f)
  while true do
    local ok, message = coroutine.resume(co, ...)
    if not ok then out(message) break end
    if coroutine.status(co) == "dead" then out("returned") break end
  end
  out(debug.traceback(co))
end
report(function(t) return t.a.b end, {})
report(function() pcall(error, "caught") local x = nil + 1 end)
report(function() coroutine.yield() coroutine.yield() error("late") end)
report(function() return setmetatable({}, {__index = function(_, k) error("no " .. k) end}).field end)
report(function() local function f(n) if n == 0 then error("tail") end return f(n - 1) end return f(3) end)
report(function() pcall(coroutine.yield) assert(false, "asserted") end)
report(function() error({}) end)
report(function() end)
local function overflow() return 1 + overflow() end
local deep = coroutine.create(overflow)
out((coroutine.resume(deep)))
out(select(2, string.gsub(debug.traceback(deep), "\n", "\n")))

-- Its variables are still shared with the closures that use them.
local get, set
local shared = coroutine.create(function()
  local v = 1
  get = function() return v end
  set = function(x) v = x end
  error("x")
end)
coroutine.resume(shared)
set(2)
out(get(), debug.getlocal(shared, 1, 1))
debug.setlocal(shared, 1, 1, 3)
out(get())

-- A wrap whose coroutine is known keeps it too.
local known
local w = coroutine.wrap(function() known = coroutine.running() local inside = "w" error("wrapped", 0) end)
out(pcall(w))
out(debug.traceback(known))
out(debug.getlocal(known, 1, 1))
out((pcall(w)))
