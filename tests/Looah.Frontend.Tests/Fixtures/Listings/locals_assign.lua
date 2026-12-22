-- Locals, assignment, adjustment and the multiple-assignment conflict.
local a
local b, c = 1
local d, e = 1, 2, 3
local f, g = h()
local i, j, k = 1, h()
local l = ...
local m, n = ...
x, y = y, x
a, b = b, a
local t = {}
local idx = 1
idx, t[idx] = idx + 1, 20
t[idx], idx = 30, idx + 1
t.x, t.y, t[1] = 1, 2
a, b, c = h()
a, b = h(), 1
local p, q, r
p, q, r = 1
gx, gy, gz = 1, 2, 3, 4
local function up()
  a = 1
  gx = a
  a, gx = gx, a
end
a = nil
b = true
c = false
t[a] = t[b]
t[nil] = true
t[true] = false
