-- Core execution (add-interpreter): arithmetic, coercion, comparison, control flow, tables, closures, varargs.
-- Expected output recorded from PUC-Rio Lua 5.1.5: lua5.1 execution.lua > execution.puc

-- Arithmetic and the modulo rule (a - floor(a/b)*b)
print(7 % 3, -7 % 3, 7 % -3, -7 % -3, 5.5 % 2, -5.5 % 2)
print(2 ^ 10, 2 ^ 0.5, -2 ^ 2, 10 / 4, 1 / 0, -1 / 0)
print(1e15, 1e16, 123456789012345, 0.1, 1/3, 100, -0)
print(3 - -3, - - 3, 2 * 3 + 4, 2 * (3 + 4), 2 ^ 3 ^ 2, -3 ^ 2)

-- String coercion
print("10" + 1, "0x10" + 0, " 5 " * 2, "1e2" / 4, 10 .. 20, 1.5 .. "")
print(pcall(function() return "abc" + 1 end))

-- Comparison
print(1 < 2, 2 <= 2, "a" < "b", "abc" < "abd", "" < "a", "Z" < "a", 1 == 1.0, "1" == 1)
print(pcall(function() return 1 < "2" end))
print(pcall(function() return {} < {} end))
print(0/0 == 0/0, 0/0 ~= 0/0, nil == false)

-- Logic
print(nil and 1, false or "x", 1 and 2, nil or false, not nil, not 0, 1 and nil or 3)

-- Loops
local s = 0
for i = 1, 10 do s = s + i end
print(s)
s = 0
for i = 10, 1, -2 do s = s + i end
print(s)
for i = 1, 3, 0.5 do io_ = i end
print(io_)
local n = 0
for i = 1, 0 do n = n + 1 end
print(n)
print(pcall(function() for i = "a", 2 do end end))
print(pcall(function() for i = 1, {} do end end))
print(pcall(function() for i = 1, 2, nil do end end))
for i = "1", "3" do io_ = i end
print(io_, type(io_))
local w = 0
while w < 5 do w = w + 1 end
repeat w = w - 1 local done = w < 3 until done
print(w)
for i = 1, 10 do if i == 4 then break end w = i end
print(w)

-- Tables
local t = {10, 20, 30, x = 1, ["y"] = 2, [3.0] = 33}
print(#t, t[1], t[3], t.x, t.y)
t[#t + 1] = 40
print(#t, t[4])
local function three() return 1, 2, 3 end
local e = {three(), three()}
print(#e, e[1], e[2], e[3], e[4])
local f = {three(), (three())}
print(#f)
local g = {three(), nil}
print(#g)
local big = {}
for i = 1, 200 do big[i] = i end
local copy = {unpack(big)}
print(#copy, copy[200])
local nested = {a = {b = {c = "deep"}}}
print(nested.a.b.c)

-- Closures: each iteration gets a fresh variable
local fns = {}
for i = 1, 3 do fns[i] = function() return i end end
print(fns[1](), fns[2](), fns[3]())
local acc = {}
local k = 1
while k <= 3 do local j = k acc[k] = function() return j end k = k + 1 end
print(acc[1](), acc[3]())
local function counter()
  local c = 0
  return function() c = c + 1 return c end, function() return c end
end
local inc, get = counter()
inc() inc()
print(get())
local function shared()
  local v = 1
  local function set(x) v = x end
  local function read() return v end
  return set, read
end
local set, read = shared()
set(42)
print(read())

-- Varargs
local function va(...) return select("#", ...), ... end
print(va())
print(va(nil, nil))
print(va(1, 2, 3))
local function va2(a, ...) local t = {...} return a, #t, ... end
print(va2(1, 2, 3))
local function pass(...) return ... end
print(pass(1, nil, 3))
print((pass(1, 2, 3)))
local function count(...) return select("#", ...) end
print(count(pass(1, 2), pass(3, 4)))
local function old(...) return arg and arg.n end
print(old(1, 2, 3))

-- Multiple assignment evaluates before assigning
local a, b = 1, 2
a, b = b, a
print(a, b)
local q = {}
local i = 1
i, q[i] = i + 1, 20
print(i, q[1], q[2])

-- Strings
print("a" .. "b" .. "c" .. 1 .. 2, #"hello", #"")
print("x\0y" == "x\0y", #"x\0y")

-- Calling through __call
local callable = setmetatable({}, {__call = function(self, a, b) return a + b end})
print(callable(3, 4))

-- Long chains of locals and upvalues
local function deep(n) if n == 0 then return 0 end return 1 + deep(n - 1) end
print(deep(1000))
