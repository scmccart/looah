-- needs: table
-- Traversal and key semantics (table spike). Output is order-independent so every layout must match exactly.
local t = {}
for i = 1, 50 do t["k" .. i] = i end
for i = 1, 20 do t[i] = i end
local count, sum = 0, 0
for k, v in pairs(t) do
  t[k] = v * 2
  count = count + 1
end
for k, v in pairs(t) do sum = sum + v end
print("assign", count, sum)

local cleared = 0
for k, v in pairs(t) do
  if v % 4 == 0 then
    t[k] = nil
    cleared = cleared + 1
  end
end
local left = 0
for k in pairs(t) do left = left + 1 end
print("clear", cleared, left)

local n = 0
local k = next(t)
while k ~= nil do
  n = n + 1
  k = next(t, k)
end
print("next", n, next({}) == nil)

local f = {}
f[1.0] = "a"
f[2] = "b"
print("float", f[1], f[2.0], #f)
f[2 ^ 53] = "big"
print("big", f[2 ^ 53])
f[0.5] = "half"
print("half", f[0.5], f[1 / 2])
f[0] = "zero"
print("negzero", f[-0])
local nz = {}
nz[-0] = 1
local nzcount = 0
for key in pairs(nz) do nzcount = nzcount + 1 end
print("negzero_key", nzcount, nz[0])

local m = {}
for i = 1, 1000 do m[i] = i end
for i = 1, 1000 do m[i] = nil end
for i = 1, 10 do m["s" .. i] = i end
for i = 1, 500 do m[i * 3] = i end
local s1, c1 = 0, 0
for key, v in pairs(m) do
  s1 = s1 + v
  c1 = c1 + 1
end
print("migrate", c1, s1)
local s2 = 0
for i = 1, 1500 do
  if m[i] then s2 = s2 + m[i] end
end
print("migrate_lookup", s2)

local a = {}
for i = 1, 10 do table.insert(a, i) end
table.insert(a, 1, 0)
print("insert", #a, a[1], a[11])
print("remove", table.remove(a), table.remove(a, 1), #a)

local s3 = 0
for i, v in ipairs({1, 2, 3, nil, 5}) do s3 = s3 + v end
print("ipairs", s3)

local b = {}
b[true] = 1
b[false] = 2
local tk, fk = {}, function() end
b[tk] = 3
b[fk] = 4
print("keys", b[true], b[false], b[tk], b[fk], b[{}])
b[tk] = nil
local c2 = 0
for key in pairs(b) do c2 = c2 + 1 end
print("keys_left", c2)

local grow = {}
for i = 1, 300 do grow["g" .. i] = i end
for i = 1, 300 do
  if i % 3 ~= 0 then grow["g" .. i] = nil end
end
for i = 301, 400 do grow["g" .. i] = i end
local c3, s4 = 0, 0
for key, v in pairs(grow) do
  c3 = c3 + 1
  s4 = s4 + v
end
print("churn", c3, s4)
