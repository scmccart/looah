-- needs: debug
-- debug.upvalueid and debug.upvaluejoin (LuaJIT 2.1, from Lua 5.2; add-luajit-extensions 3.6).
local a, b = 1, 2
local function f() return a, b end
local function g() return b, a end
print(debug.upvalueid(f, 1) == debug.upvalueid(g, 2), debug.upvalueid(f, 1) == debug.upvalueid(f, 2))
print(type(debug.upvalueid(f, 1)), debug.upvalueid(f, 1) == debug.upvalueid(f, 1))
print(pcall(debug.upvalueid, f, 3))
print(pcall(debug.upvalueid, f, 0))
print(pcall(debug.upvalueid, {}, 1))
print(pcall(debug.upvalueid, f))

-- The same variable keeps its id after its scope ends, and closures made in a loop each get their own.
local made = {}
for i = 1, 1000 do
  made[i] = function() return i end
end
local ids, distinct = {}, 0
for i = 1, 1000 do
  local id = debug.upvalueid(made[i], 1)
  if not ids[id] then distinct = distinct + 1 end
  ids[id] = true
end
print(distinct)
local function counter()
  local n = 0
  return function() n = n + 1 return n end, function() return n end
end
local inc, get = counter()
local before = debug.upvalueid(inc, 1)
inc()
print(debug.upvalueid(get, 1) == before, get())
collectgarbage()
print(debug.upvalueid(inc, 1) == before)

-- upvaluejoin: f's first upvalue becomes g's first (b).
debug.upvaluejoin(f, 1, g, 1)
print(f())
print(debug.upvalueid(f, 1) == debug.upvalueid(g, 1))
b = 20
print(f())
print(select("#", debug.upvaluejoin(f, 2, g, 1)))
print(f())
print(pcall(debug.upvaluejoin, f, 3, g, 1))
print(pcall(debug.upvaluejoin, f, 1, g, 3))
print(pcall(debug.upvaluejoin, print, 1, g, 1))
print(pcall(debug.upvaluejoin, f, 1, print, 1))
print(pcall(debug.upvaluejoin, f, 1, g))
-- Joined, a write through one closure shows in the other.
local function setter() a = "written" end
local function reader() return a end
debug.upvaluejoin(reader, 1, inc, 1)
print(reader())
inc()
print(reader())
debug.upvaluejoin(setter, 1, inc, 1)
setter()
print(get(), reader())
