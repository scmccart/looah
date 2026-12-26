-- needs: debug
-- ?. and ?? (add-luajit-3-syntax D4).
local log = {}
local function trace(name, ...) log[#log + 1] = name return ... end
local function flush(...) print(table.concat(log, " "), ...) log = {} end
local function try(f, ...) print((select(2, pcall(f, ...)))) end

-- Every form, on something and on nothing.
local function id(...) return ... end
local o = { k = 1, t = { u = { v = 2 } }, f = id, [3] = "three" }
function o:m(x) return self == o, x end
local none
print(o?.k, o?.["k"], o?.[1 + 2], id?.(4), id?."s", id?.'s', id?.[[s]], id?.{ 5 }[1], o?.:m(6), o:m?.(7), o?.f(8), o?.f?.(9))
print(none?.k, none?.["k"], none?.[1 + 2], none?.(4), none?."s", none?.'s', none?.[[s]], none?.{ 5 }, none?.:m(6), o:zz?.(7), o?.zz?.(8))
print(o?.t.u.v, o?.t?.u?.v, o?.z?.u.v.w.x, o.z?.u.v, o?.:m?.(1), none?.:m?.(1), o?.t["u"].v, (o)?.k, ("abc")?.:len(), ("abc")?.x)

-- Only nil: false is indexed, and so is what isn't marked.
try(function() return (false)?.k end)
try(function() local a = {} return a?.b.c end)
try(function() local a = false return a?.() end)
try(function() local a = 5 return a?.b end)
try(function() local a = {} return a?.x?.y.z, a.x.y end)

-- A skipped chain evaluates none of the rest. Parentheses end the chain.
print(none?.[trace("key", 1)], none?.(trace("arg", 1)), none?.a[trace("later", 1)].b(trace("call", 1)), none?.:m(trace("method", 1)))
flush()
print(o?.[trace("key", "k")], id?.(trace("arg", 1)), o?.:m(trace("method", 1)), trace("base", none)?.x)
flush()
try(function() return (none?.b).c end)
try(function() return none?.b .. "x" end)
print(none?.b == nil, not none?.b, #(none?.b ?? "four"), -(none?.b ?? 5))

-- How many results a chain gives: all of them in a declaration, an assignment and a for list, and one elsewhere.
local function three() return 1, 2, 3 end
local function count(...) return select("#", ...) end
do
  local a, b, c, d = three?.() print(a, b, c, d)
  local a, b, c = none?.() print(a, b, c)
  local a, b = 0, three?.() print(a, b)
  local a, b, c = 0, o?.f(7, 8) print(a, b, c)
  local a = three?.(), 5 print(a)
  local a, b = (three?.()) print(a, b)
  local a, b, c = 9, none?.f() print(a, b, c)
  a, b, c = three?.() print(a, b, c)
  a, b, c = none?.() print(a, b, c)
  o.x, o.y, o.z = 0, three?.() print(o.x, o.y, o.z)
  a, b = three?.(), three?.(), 5 print(a, b)
  a = three?.() print(a)
end
for i, v in ipairs?.{ "a", "b" } do io.write(i, v, " ") end
for k, v in next, { "c" } do io.write(k, v, " ") end
print()
try(function() for k in none?.() do end end)
print(count(three?.()), count(none?.()), count(0, three?.()), count(three?.(), 0), #{ three?.() }, #{ three?.(), three?.() })
print((function() return three?.() end)(), count((function() return none?.() end)()))
print(three?.(), three?.() + 1, ({ three?.() })[1] == nil)

-- return f?.() is no tail call.
local function traced() return debug.traceback() end
print((function() return traced?.() end)():find("in function <navigation.lua:60>", 1, true) ~= nil)

-- As statements: calls and assignments are skipped whole.
none?.() none?.a.b() none?.:m(trace("arg")) none?.x = trace("value", 1) none?.x.y[trace("key")] = trace("value", 1)
flush()
o?.f(trace("arg")) o?.new = trace("value", 1) o?.t.w = trace("value", 2, 3) o?.t?.u.v = trace("value", 4) o.zz?.y = trace("value", 5)
flush(o.new, o.t.w, o.t.u.v, o.zz)
o?.[trace("key", "a")] = trace("value", 6) o?.:m(trace("arg", 1))
flush(o.a)
local seen = setmetatable({}, { __index = function(_, k) return trace("get " .. k, nil) end, __newindex = function(_, k, v) trace("set " .. k) end })
seen?.p = 1 seen.q?.r = 1 local _ = seen.s?.t.u
flush()

-- ??, which also tests nil only, and takes its right operand only if it needs it.
print(1 ?? 2, nil ?? 2, false ?? 2, nil ?? nil ?? 3, nil ?? false ?? 3, nil ?? nil)
print(trace("a", 1) ?? trace("b", 2), trace("c", nil) ?? trace("d", 3), trace("e", nil) ?? trace("f", nil) ?? trace("g", 4))
flush()
local x, y = nil, 5
print(x ?? y, y ?? x, x ?? x ?? y, (x ?? y) + 1, x ?? y + 1, x == nil ?? 1, x ?? three(), count(x ?? three()), y ?? error("never"))
x = x ?? 7 y = x ?? 8 print(x, y)
print(none?.a ?? "default", o?.k ?? "default", (o?.zz?.k?.j == nil) ?? 0, none?.a ?? none?.b ?? o.k)
if x ?? false then print "then" end
if none ?? false then print "never" end
while none ?? false do print "never" end
print(not (none ?? false), (none ?? false) and 1 or 2, none ?? false or 3, (none ?? 1) == 1 ? "one" : "other")

-- __eq has no say in what is nil.
local odd = setmetatable({ k = "found" }, { __eq = function() return true end })
print(odd?.k, (odd ?? 1) == odd)
