-- Metamethods (add-interpreter): every event, operand order, fallbacks and loops.
-- Expected output recorded from PUC-Rio Lua 5.1.5: lua5.1 metatables.lua > metatables.puc

local log = {}
local function note(s) log[#log + 1] = s end
local function flush() print(table_concat_(log)) log = {} end
function table_concat_(t) local s = "" for i = 1, #t do s = s .. (i > 1 and " " or "") .. t[i] end return s end

local V = {}
V.__index = V
local function vec(x) return setmetatable({x = x}, V) end
V.__add = function(a, b)
  local ax = type(a) == "table" and a.x or a
  local bx = type(b) == "table" and b.x or b
  return vec(ax + bx)
end
V.__sub = function(a, b) return vec((type(a) == "table" and a.x or a) - (type(b) == "table" and b.x or b)) end
V.__mul = function(a, b) note("mul") return "mul" end
V.__div = function(a, b) return "div" end
V.__mod = function(a, b) return "mod" end
V.__pow = function(a, b) return "pow" end
V.__unm = function(a) return vec(-a.x) end
V.__concat = function(a, b)
  return (type(a) == "table" and "V" .. a.x or a) .. "|" .. (type(b) == "table" and "V" .. b.x or b)
end
V.__len = function(a) return 99 end
V.__eq = function(a, b) note("eq") return a.x == b.x end
V.__lt = function(a, b) note("lt") return a.x < b.x end
V.__le = function(a, b) note("le") return a.x <= b.x end
function V:get() return self.x end

local a, b = vec(1), vec(2)
print((a + b).x, (a + 10).x, (10 + a).x, (a - b).x, (5 - a).x, (-a).x)
print(a * b, a / 2, 2 % a, a ^ a)
print(a .. b, a .. "s", "s" .. a, 1 .. a, a .. b .. "end")
print(#a, a:get(), b:get())

-- __eq: only for two tables (or two userdata) with the same metamethod
print(a == vec(1), a == b, a ~= vec(1), a == 1)
flush()
local other = setmetatable({x = 1}, {__eq = function() return true end})
print(a == other)
local same = {__eq = function() note("same") return true end}
print(setmetatable({}, same) == setmetatable({}, same))
flush()
print(rawequal(a, vec(1)))

-- __lt and __le, and __le falling back to not __lt(b, a)
print(a < b, b < a, a <= b, b <= a, a > b, a >= b)
flush()
local L = {__lt = function(x, y) note("onlylt") return x.v < y.v end}
local l1, l2 = setmetatable({v = 1}, L), setmetatable({v = 2}, L)
print(l1 <= l2, l2 <= l1)
flush()
print(pcall(function() return a < 1 end))
print(pcall(function() return {} <= {} end))

-- __index: function, table chain, rawget
local base = {inherited = "yes"}
local mid = setmetatable({middle = "m"}, {__index = base})
local top = setmetatable({}, {__index = mid})
print(top.inherited, top.middle, top.none, rawget(top, "inherited"))
local fn = setmetatable({}, {__index = function(t, k) return k .. "!" end})
print(fn.hello, fn[1])
local selfcheck = setmetatable({}, {__index = function(t, k) return t end})
print(selfcheck.anything == selfcheck)
local loop = setmetatable({}, {})
getmetatable(loop).__index = loop
print(pcall(function() return loop.x end))

-- __newindex: function, table, existing keys bypass it
local store = {}
local prox = setmetatable({}, {__newindex = store})
prox.a = 1
print(rawget(prox, "a"), store.a)
local seen = {}
local watch = setmetatable({}, {__newindex = function(t, k, v) seen[#seen + 1] = k rawset(t, k, v * 2) end})
watch.x = 1
watch.x = 5
print(watch.x, #seen)
local wloop = setmetatable({}, {})
getmetatable(wloop).__newindex = wloop
print(pcall(function() wloop.x = 1 end))

-- __len is ignored for tables in 5.1, but a table operand's __unm etc. still apply
print(#setmetatable({1, 2, 3}, {__len = function() return 0 end}))

-- __call with arguments and results
local C = setmetatable({}, {__call = function(self, ...) return select("#", ...), ... end})
print(C(1, 2, 3))
print(pcall(function() local t = {} t() end))

-- Changing a metatable takes effect at once
local late = {}
local lt = setmetatable({}, late)
print(lt.k)
late.__index = function() return "late" end
print(lt.k)
late.__index = nil
print(lt.k)

-- Metamethods calling metamethods
local deep = setmetatable({}, {__index = function(t, k) return a + b end})
print(deep.z.x)

-- __concat with numbers and many operands
local CC = setmetatable({}, {__concat = function(x, y)
  local xs = type(x) == "table" and "T" or x
  local ys = type(y) == "table" and "T" or y
  return xs .. ys
end})
print(1 .. 2 .. CC .. 3 .. 4)
print(CC .. CC)

-- Errors inside metamethods propagate
print(pcall(function() return setmetatable({}, {__add = function() error("in add") end}) + 1 end))
print(pcall(function() return setmetatable({}, {__index = function() error("in index", 0) end}).x end))

-- __index on a non-table value through a type metatable isn't available without the string library;
-- indexing other types fails
print(pcall(function() local n = 5 return n.x end))
print(pcall(function() local b = true b.x = 1 end))
