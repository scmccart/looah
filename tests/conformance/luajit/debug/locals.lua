-- needs: debug
-- debug.getlocal on a function names its parameters, and negative indexes read a vararg function's extra arguments
-- as "(*vararg)" (LuaJIT 2.1, from Lua 5.2; add-luajit-extensions 3.6).
print(debug.getlocal(function(a, b, ...) local c end, 1))
print(debug.getlocal(function(a, b) local c end, 2))
print(debug.getlocal(function(a, b) local c end, 3))
print(debug.getlocal(function(...) local c end, 1))
print(debug.getlocal(function(a) end, 0))
print(debug.getlocal(function(a) end, -1))
print(debug.getlocal(print, 1))
print(select("#", debug.getlocal(function(a) end, 1)))
print(pcall(debug.getlocal, {}, 1))
print(pcall(debug.getlocal, function() end))

-- (Positive indexes in a vararg function differ: PUC-Rio 5.1, which looah follows, declares a local "arg" first.)
local function va(...)
  local x = "local"
  local n1, v1 = debug.getlocal(1, -1)
  local n2, v2 = debug.getlocal(1, -2)
  local n3, v3 = debug.getlocal(1, -3)
  return n1, v1, n2, v2, n3, v3, x
end
print(va("p", "q"))
print(va())
print(va(nil, nil))
local function va2(...)
  print(debug.setlocal(1, -1, "set"), ...)
  print(debug.setlocal(1, -3, "x"), ...)
end
va2("orig", 2)
local function fixed(a, ...)
  local name, value = debug.getlocal(1, -1)
  return name, value
end
print(fixed(1, 2, 3))
print(fixed(1))
local function nova(a) local name, value = debug.getlocal(1, -1) return name, value end
print(nova(1))
-- From another level, and in a coroutine. (No tail calls: a tail call replaces the level asked about.)
local function inner() local name, value = debug.getlocal(2, -2) return name, value end
local function outer(...) local name, value = inner() return name, value end
print(outer("one", "two"))
local co = coroutine.create(function(...) coroutine.yield() end)
coroutine.resume(co, "c1", "c2")
print(debug.getlocal(co, 1, -1))
print(debug.getlocal(co, 1, -2))
print(debug.getlocal(co, 1, -3))
