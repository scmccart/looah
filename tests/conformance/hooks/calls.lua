-- needs: debug
-- Call, return and tail-return events, with the line events between them: Lua and library functions, tail calls,
-- metamethods, iterators, and pcall and xpcall.
local events = {}
local function hook(event, line)
  events[#events + 1] = line and (event .. " " .. line) or event
end

local function show(title)
  print(title .. ": " .. table.concat(events, ", "))
  events = {}
end

local function add(a, b)
  return a + b
end

local function twice(x) return add(x, x) end

local function countdown(n)
  if n == 0 then return "done" end
  return countdown(n - 1)
end

debug.sethook(hook, "crl")
local s = add(1, 2)
debug.sethook()
show("lua call")

debug.sethook(hook, "cr")
local r = math.floor(2.5)
debug.sethook()
show("library call")

debug.sethook(hook, "crl")
s = twice(3)
debug.sethook()
show("tail call")

debug.sethook(hook, "cr")
s = countdown(3)
debug.sethook()
show("tail calls")

debug.sethook(hook, "cr")
s = select("#", string.rep("x", 3), tostring(4))
debug.sethook()
show("nested arguments")

local mt = {
  __index = function(t, k) return k .. "!" end,
  __add = function(a, b) return 42 end,
}
local obj = setmetatable({}, mt)
debug.sethook(hook, "crl")
s = obj.x
s = obj + 1
debug.sethook()
show("metamethods")

local function iter(t, i)
  if i < #t then return i + 1, t[i + 1] end
end
debug.sethook(hook, "crl")
for i, v in iter, { "a", "b" }, 0 do
  s = v
end
debug.sethook()
show("lua iterator")

debug.sethook(hook, "cr")
for k, v in ipairs({ 1, 2 }) do
  s = v
end
debug.sethook()
show("library iterator")

debug.sethook(hook, "crl")
local ok = pcall(add, 1, 2)
debug.sethook()
show("pcall")

debug.sethook(hook, "cr")
ok = pcall(error, "x")
debug.sethook()
show("pcall error")

debug.sethook(hook, "cr")
ok = pcall(function() local y = nil + 1 end)
debug.sethook()
show("pcall runtime error")

debug.sethook(hook, "cr")
ok = xpcall(function() error("y") end, function(m) return "handled" end)
debug.sethook()
show("xpcall")

debug.sethook(hook, "cr")
ok = pcall(pcall, add, 1, 2)
debug.sethook()
show("pcall of pcall")

local function varargs(...)
  return select("#", ...)
end
debug.sethook(hook, "crl")
s = varargs(1, 2, 3)
debug.sethook()
show("varargs")

debug.sethook(hook, "r")
s = add(1, 1)
debug.sethook()
show("returns only")

debug.sethook(hook, "c")
s = add(1, 1)
debug.sethook()
show("calls only")
