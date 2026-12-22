-- Arithmetic, folding, precedence, comparisons and logic.
local a, b, c = 1, 2, 3
x = 1 + 2 * 3 - 4 / 2
y = 2 ^ 3 ^ 2
z = -2 ^ 2
w = 1 .. 2 .. 3
v = a + b * c - a / b % c ^ a
u = -a, not a, #a, not not b, - -a
t = 5 % 0, 0 / 0, 1 / 0, 7 % 3, -7 % 3, 2 ^ 0.5, - 3
s = a == b, a ~= b, a < b, a <= b, a > b, a >= b, 1 < a, a > 1
r = a and b or c
q = a or b and c
p = not (a == b) and (b < c or c < a)
o = a .. b .. c .. "s" .. 1
n = (a), (f()), (...)
m = a and nil, nil or a, false and a, true or a, a and true
l = x.y.z[1][a + 1]
k = #"abc" .. -x
if a and b then j = 1 end
if not a or not b then j = 2 end
if a == nil then j = 3 end
if nil then j = 4 end
if 1 then j = 5 end
if a ~= b == c then j = 6 end
i = a
  +
  b
h = f(a,
  b,
  c)
