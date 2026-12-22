-- Calls, tail calls, pcall and xpcall (add-interpreter).
-- Expected output recorded from PUC-Rio Lua 5.1.5: lua5.1 calls.lua > calls.puc

-- Tail calls run in constant stack
local function loop(n) if n == 0 then return "done" end return loop(n - 1) end
print(loop(1000000))
local even, odd
function even(n) if n == 0 then return true end return odd(n - 1) end
function odd(n) if n == 0 then return false end return even(n - 1) end
print(even(1000001))
local function tailhost(...) return select("#", ...) end
local function tc(...) return tailhost(...) end
print(tc(1, 2, 3))
local function tailmulti() return loop(3), 1 end
print(tailmulti())

-- Results adjust to what the caller wants
local function many() return 1, 2, 3 end
local x, y, z, w = many()
print(x, y, z, w)
local p = many()
print(p)
print(many(), many())
print((many()))

-- pcall
print(pcall(error, "msg"))
print(pcall(error, "msg", 0))
print(pcall(error))
print(select("#", pcall(error, {})), type(select(2, pcall(error, {}))))
print(pcall(function(...) return ... end, 1, 2))
print(pcall(nil))
print(pcall(pcall))
print(select("#", pcall(error)))
print(pcall(function() error("lvl1") end))
print(pcall(function() error("lvl2", 2) end))
print(pcall(function() local t = nil; return t.x end))
print(pcall(pcall, error, "x"))

-- Nested protected calls unwind to the innermost
print(pcall(function()
  local ok, err = pcall(error, "inner")
  return "after", ok, err
end))

-- xpcall
print(xpcall(function() error("boom") end, function(m) return "handled: " .. m end))
print(xpcall(function() return 1, 2 end, print))
print(xpcall(function() error({code = 7}) end, function(e) return e.code end))
print(xpcall(function() local x = nil + 1 end, function(m) return "H:" .. m end))

-- Upvalues are closed when a protected call fails
local getter
pcall(function()
  local captured = "kept"
  getter = function() return captured end
  error("x")
end)
print(getter())

-- Errors across .NET functions: pcall through a host function's callback
local r = {pcall(select, -1, "a", "b")}
print(r[1], r[2])
print(pcall(select, 0))

-- Deep recursion
local function sum(n) if n == 0 then return 0 end return n + sum(n - 1) end
print(sum(10000))

-- Error objects of every type
local objects = {"s", 1, true, false}
for i = 1, #objects do
  local ok, e = pcall(error, objects[i])
  print(ok, e, type(e))
end
print(pcall(error, nil))

-- A closure made by an error handler that then fails keeps its own variable
local leaked
print(xpcall(error, function(m) local v = "captured" leaked = function() return v end error("again") end))
local function reuse(a, b, c, d, e, f) local g, h = "x", "y" return a end
reuse(1, 2, 3, 4, 5, 6)
print(leaked())

-- A protected iterator that fails still steps the loop: the status becomes the control value (review B1)
local seen = ""
local function it(c) seen = seen .. tostring(c) .. "," error("e", 0) end
local k = 0
for st, msg in pcall, it, "init" do k = k + 1 if k == 3 then break end end
print(seen, k)

-- A handler that fails is called again with its own error (review B5)
print(xpcall(function() error("a", 0) end, function(m) if m == "a" then error("b", 0) end return "handled " .. tostring(m) end))
print(xpcall(function() error("a", 0) end, function(m) error(m .. "!", 0) end))
