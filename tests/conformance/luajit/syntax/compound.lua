-- Compound assignment (add-luajit-3-syntax D5).
local a = 10
a += 5 print(a) a -= 3 print(a) a *= 2 print(a) a /= 4 print(a) a %= 4 print(a) a ..= "x" print(a)
a = 6
a &= 3 print(a) a |= 9 print(a) a ~= 1 print(a) a <<= 4 print(a) a >>= 1 print(a) a = -80 a ~>>= 3 print(a)
a ~>>= 1 a+=1 a..="y" print(a)

-- The right side is a whole expression.
a = 3
a *= 3 + 4 print(a) a -= 1 == 1 ? 1 : 2 print(a) a ..= "b" .. "c" print(a) a = 1 a += 2 ?? 3 print(a) a = 2 a *= (function() return 3, 4 end)() print(a)

-- The target's table and key are evaluated once, then the old value is read, then the right side is evaluated.
local log = {}
local function trace(name, ...) log[#log + 1] = name return ... end
local store = { k = 1 }
local traced = setmetatable({}, {
  __index = function(_, k) return trace("get " .. tostring(k), store[k]) end,
  __newindex = function(_, k, v) trace("set " .. tostring(k)) store[k] = v end,
})
trace("base", traced)[trace("key", "k")] += trace("value", 5)
print(table.concat(log, ", "), store.k)
log = {}
traced.k ..= trace("value", "s")
trace("base", { t = traced }).t.k ..= trace("value", "t")
print(table.concat(log, ", "), store.k)

-- What the right side does to the target: a local is used in place, anything else was read before; .. reads first.
do
  local l = 1
  local function f() l = 10 return 1 end
  l += f() print(l)
  l = 1 l = l + f() print(l)
  l = "1" l ..= f() print(l)
  l = 1 l -= f() print(l)
end
do
  local u = 1
  local function f() u = 10 return 1 end
  local function g() u += f() return u end
  print(g())
end
global = 1
local function setglobal() global = 10 return 1 end
global += setglobal() print(global)
local t = { x = 1, [1] = 5 }
local function setfield() t.x = 10 t = { x = 100, [1] = 50 } return 1 end
local old = t
t.x += setfield() print(t.x, old.x)
local i = 1
local function seti() i = 2 return 1 end
t[i] += seti() print(t[1], t[2], i)

-- Locals as table and key, constants as key, and nested targets.
local k = "x"
t = { x = 1, y = { z = { 7 } } }
t[k] += 1 t["x"] *= 10 t.y.z[1] -= 2 t.y.z[#t.y.z] <<= 1 (t).x += 1 print(t.x, t.y.z[1])
t[t.x] = 1 t[t.x] += t[t.x] print(t[21])

-- Metamethods run as in the long form, with two arguments.
local events = {}
local mt = {}
for _, e in ipairs { "add", "sub", "mul", "div", "mod", "concat" } do
  mt["__" .. e] = function(...) events[#events + 1] = e .. select("#", ...) .. type(...) .. type((select(2, ...))) return (...) end
end
local object = setmetatable({}, mt)
local v = object v += 1 v -= 1 v *= 1 v /= 1 v %= 1 v ..= "s"
print(table.concat(events, " "))
events = {}
v = 1 v += object v = "s" v ..= object
print(table.concat(events, " "))

-- With ?., the whole statement is skipped.
local none
none?.x += error("never")
none?.x.y ..= error("never")
local some = { n = 1, s = { m = "a" } }
some?.n += 1 some?.s.m ..= "b" some?.s?.m ..= "c" some.none?.x += error("never")
print(some.n, some.s.m)

-- One result, and the statement ends there.
local function many() return 2, 3 end
a = 1 a += many() print(a)
a = 1 a += 1; (function() a += 1 end)() print(a)
for n = 1, 3 do a += n end print(a)
a = 1 a +== 1 print(a)
