-- xpcall passes its extra arguments to the function it calls (LuaJIT 2.1, from Lua 5.2; add-luajit-extensions 3.3).
local function count(...) return select("#", ...), ... end
local function handler(m) return "handled: " .. tostring(m) end

print(xpcall(count, handler))
print(xpcall(count, handler, 1, nil, 3, nil))
print(xpcall(function(a, b) return a + b end, print, 2, 3))
print(xpcall(function(a) error(a, 0) end, handler, "raised"))
print(xpcall(error, handler, "direct", 0))
print(xpcall(error, function(m) return type(m) end, { "table" }))
print(pcall(xpcall, count, handler, "nested", 2))
print(pcall(pcall, xpcall, count, handler, "deeper"))
print(xpcall(xpcall, handler, count, handler, "inner"))
print(xpcall(select, handler, "#", 1, 2, 3))
print(xpcall(nil, handler, 1))
-- A Lua function's frame and a .NET function's, called with many arguments.
local many = {}
for i = 1, 200 do many[i] = i end
print(xpcall(count, handler, unpack(many)))
print(select("#", xpcall(math.max, handler, unpack(many))), (select(2, xpcall(math.max, handler, unpack(many)))))
local co = coroutine.wrap(function(...)
  return xpcall(function(...) return coroutine.yield(...) end, handler, ...)
end)
print(co("in", "coroutine"))
print(co("resumed"))
