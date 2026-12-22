-- needs: debug
-- Hooks belong to a thread: one set on the main thread doesn't run in a coroutine, one set on a coroutine runs only
-- there, across its yields and resumes; gethook reports a thread's hook.
local events = {}
local function record(tag)
  return function(e, l) events[#events + 1] = tag .. " " .. e .. (l and (" " .. l) or "") end
end

local function show(title)
  print(title .. ": " .. table.concat(events, ", "))
  events = {}
end

local co = coroutine.create(function(a)
  local b = coroutine.yield(a + 1)
  local c = b * 2
  coroutine.yield(c)
  return "end"
end)

debug.sethook(record("main"), "l")
print(coroutine.resume(co, 1))
debug.sethook()
show("main hook, coroutine runs")

debug.sethook(co, record("co"), "crl")
print(coroutine.resume(co, 5))
print(coroutine.resume(co))
show("coroutine hook")
print(coroutine.status(co))
local h, mask, n = debug.gethook(co)
print(type(h), mask, n)
debug.sethook(co)
print(debug.gethook(co))

-- A coroutine sets its own hook while running, then yields.
local co2 = coroutine.wrap(function()
  debug.sethook(record("self"), "l")
  local x = 1
  coroutine.yield(x)
  x = x + 1
  debug.sethook()
  return x
end)
print(co2())
local m = 1
print(co2())
show("set inside a coroutine")

-- A coroutine created while a hook is set gets its mask and count but not the hook, which belongs to the thread that
-- set it (ldblib's hookf finds no hook for the new thread).
local lines = {}
debug.sethook(function(e, l) lines[#lines + 1] = l end, "l", 0)
local co4 = coroutine.create(function()
  local a = 1
  return debug.gethook()
end)
print(coroutine.resume(co4))
debug.sethook()
print(table.concat(lines, " "))
print(debug.gethook(co4))
