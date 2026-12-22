-- needs: coroutine
-- The coroutine library (§5.2): passing values, status, running, wrap, and resumes that fail.

local function join(...)
  local s = ""
  for i = 1, select("#", ...) do
    local v = select(i, ...)
    s = s .. (i > 1 and " " or "") .. tostring(v)
  end
  return s
end

-- Values both ways.
local co = coroutine.create(function(a, b)
  print("started", a, b)
  local c, d = coroutine.yield(a + b, a * b)
  print("resumed with", c, d)
  local e = coroutine.yield()
  print("resumed again with", e)
  return "done", 42
end)
print(type(co), coroutine.status(co))
print(join(coroutine.resume(co, 2, 3)))
print(coroutine.status(co))
print(join(coroutine.resume(co, "x", "y")))
print(join(coroutine.resume(co, nil)))
print(coroutine.status(co))
print(join(coroutine.resume(co)))
print(join(coroutine.resume(co, 1)))

-- Status from inside, and from a coroutine it resumed.
local outer
outer = coroutine.create(function()
  print("inside:", coroutine.status(outer))
  print("running is self:", coroutine.running() == outer)
  local inner = coroutine.create(function()
    print("outer from inner:", coroutine.status(outer))
  end)
  coroutine.resume(inner)
  print("inner after:", coroutine.status(inner))
end)
coroutine.resume(outer)
print("main running:", coroutine.running())

-- Resuming itself.
local selfish
selfish = coroutine.create(function()
  print(join(coroutine.resume(selfish)))
end)
coroutine.resume(selfish)

-- Errors end the coroutine.
local bad = coroutine.create(function() error("oops") end)
print(join(coroutine.resume(bad)))
print(coroutine.status(bad))
local badtable = coroutine.create(function() error({ code = 7 }) end)
local ok, e = coroutine.resume(badtable)
print(ok, type(e), e.code)
local nonstring = coroutine.create(function() error() end)
print(join(coroutine.resume(nonstring)))

-- wrap.
local gen = coroutine.wrap(function(n)
  for i = 1, n do coroutine.yield(i) end
  return "end"
end)
print(gen(3), gen(), gen(), gen())
print(pcall(gen))
local t = {}
local thrower = coroutine.wrap(function() error(t) end)
local ok2, e2 = pcall(thrower)
print(ok2, e2 == t)
local stringly = coroutine.wrap(function() error("plain", 0) end)
print(pcall(stringly))
local numbered = coroutine.wrap(function() error(12, 0) end)
print(pcall(numbered))

-- Generators in a for loop.
local function range(n)
  return coroutine.wrap(function() for i = 1, n do coroutine.yield(i, i * i) end end)
end
for i, sq in range(4) do print(i, sq) end

-- Argument checks.
print(pcall(coroutine.resume, 1))
print(pcall(coroutine.status, nil))
print(pcall(coroutine.create, 1))
print(pcall(coroutine.wrap))
print(select("#", coroutine.resume(coroutine.create(function() end))))
print(join(coroutine.resume(coroutine.create(function(...) return select("#", ...), ... end), nil, nil)))
