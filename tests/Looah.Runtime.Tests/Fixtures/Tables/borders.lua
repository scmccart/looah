-- Border cases for #t (table spike). Each line: name, #t, and whether #t is a valid border.
-- The exact border is layout-dependent in Lua 5.1; validity is the requirement.
local function check(name, t)
  local n = #t
  local valid = (n == 0 and t[1] == nil) or (t[n] ~= nil and t[n + 1] == nil)
  print(name, n, valid)
end
check("empty", {})
check("seq5", {1, 2, 3, 4, 5})
check("ctor_hole", {1, 2, nil, 4})
check("ctor_trailing_nil", {1, 2, 3, nil})
check("ctor_first_nil", {nil, 2, 3})
local t = {}
for i = 1, 10 do t[i] = i end
check("fill10", t)
t[10] = nil
check("fill10_pop", t)
t[5] = nil
check("fill10_hole5", t)
local u = {}
u[1] = 1 u[2] = 2 u[4] = 4
check("sparse124", u)
local v = {}
for i = 1, 8 do v[i] = i end
for i = 1, 8 do v[i] = nil end
check("cleared8", v)
local w = {}
for i = 10, 1, -1 do w[i] = i end
check("reverse10", w)
local x = {}
x[1] = 1 x[3] = 3 x[5] = 5 x[2] = 2
check("fill1352", x)
local y = {n = 1}
for i = 1, 6 do y[i] = i end
y[3] = nil
check("mixed_hole3", y)
local z = {}
for i = 1, 100 do z[i] = i end
for i = 1, 100, 2 do z[i] = nil end
check("odd_cleared100", z)
local q = {1, 2, 3}
q[5] = 5
check("gap4", q)
q[4] = 4
check("gap_filled", q)
local r = {}
r[2] = 2
check("only2", r)
local s = {}
for i = 1, 64 do s[i] = i end
s[33] = nil
check("hole33_of64", s)
local hb = {}
for i = 1, 20 do hb[i * 2] = i end
check("evens40", hb)
local big = {}
for i = 1, 1000 do big[i] = i end
big[1000] = nil big[999] = nil big[500] = nil
check("big_tail_cleared", big)
