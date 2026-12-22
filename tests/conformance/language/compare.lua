print(1 < 2, 2 < 1, 1 <= 1, 2 >= 3, 1 == 1, 1 ~= 1)
print("a" < "b", "abc" < "abd", "abc" < "ab", "a" == "a")
print(nil == false, 0 == false, "1" == 1)
local t = {}
local u = t
print(t == u, t == {}, t ~= {})
local v = 3 > 2
print(v, not v, not nil, not 0)
print(1 and 2, nil and 1, false or "x", nil or false, 1 or error("no"))
local n = nil
print(n and n.x, n or "default")
if 1 < 2 and 2 < 3 then print("chain ok") end
if not (1 > 2) or false then print("not ok") end
