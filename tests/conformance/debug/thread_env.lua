-- needs: debug
-- A thread's environment (§2.9): level 0 of getfenv and setfenv, debug.getfenv and setfenv of a thread, what later
-- loads get, and what a new coroutine starts with.
local G = _G
local function env(name) return setmetatable({name = name}, {__index = G}) end
name = "globals"
local a, b = env("a"), env("b")
local function names()
  local loaded = loadstring("return name")()
  local pieces = {"return ", "name"}
  local i = 0
  local read = load(function() i = i + 1 return pieces[i] end)()
  return getfenv(0).name, loaded, read, name
end
print(names())
print(select("#", setfenv(0, a)))
print(names())
print(getfenv(0) == a, getfenv(1) == G, getfenv(names) == G)

-- A .NET (C) function's environment is the running thread's for getfenv, and its own for debug.getfenv.
print(getfenv(print) == a, getfenv(0.5) == a, debug.getfenv(print) == G)
print(pcall(function() return getfenv(2) == a end))

-- A closure made meanwhile has its maker's environment.
print((function() return name end)())

-- A new coroutine starts with its creator's, and keeps it.
local early = coroutine.create(function() coroutine.yield(names()) return names() end)
local wrapped = coroutine.wrap(names)
setfenv(0, G)
print(coroutine.resume(early))
print(wrapped())
print(names())
print(debug.getfenv(early) == a, debug.setfenv(early, b) == early, debug.getfenv(early) == b)
print(coroutine.resume(early))
print(coroutine.status(early), debug.getfenv(early) == b)

-- What a coroutine sets is its own.
local own = coroutine.wrap(function() setfenv(0, b) coroutine.yield(names()) return names() end)
print(own())
print(names())
print(own())
print(coroutine.wrap(names)())
print(debug.getfenv(coroutine.create(names)) == G)

-- Arguments.
print(select("#", setfenv("0", a)), getfenv("0") == a)
print(select("#", setfenv(0, G)), getfenv(0) == G)
print(pcall(setfenv, 0))
print(pcall(setfenv, 0, 1))
print(pcall(setfenv, 0.5, a))
print(pcall(setfenv, -1, a))
print((pcall(setfenv, early, a)))
print((pcall(getfenv, early)))
print(pcall(debug.setfenv, 0, a))
print(pcall(debug.setfenv, early))
print(getfenv(0) == G)
