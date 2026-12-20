local t = {10, 20, 30, x = "ex", ["y z"] = 5}
print(t[1], t[2], t[3], t[4], t.x, t["y z"], #t)
t[4] = 40
t[#t + 1] = 50
print(#t, t[5])
t.x = nil
print(t.x)
local nested = {a = {b = {c = "deep"}}}
print(nested.a.b.c)
nested.a.b.c = "changed"
print(nested["a"]["b"]["c"])
local grid = {}
for i = 1, 3 do
  grid[i] = {}
  for j = 1, 3 do grid[i][j] = i * j end
end
print(grid[2][3], grid[3][3])
local keys = {}
keys[1.5] = "float"; keys[true] = "bool"; keys["1"] = "str"; keys[1] = "int"
print(keys[1.5], keys[true], keys["1"], keys[1], keys[2 - 1])
local base = {greet = "hi", n = 1}
local obj = setmetatable({n = 2}, {__index = base})
print(obj.greet, obj.n, obj.missing)
local chain = setmetatable({}, {__index = obj})
print(chain.greet, chain.n)
print(#"hello", #{1, 2, 3})
local s = {}
for i = 1, 100 do s[i] = i end
print(#s, s[100])
