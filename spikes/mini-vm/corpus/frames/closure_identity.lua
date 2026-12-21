-- Closure identity in Lua 5.1: may a function expression with no upvalues return one shared closure?
local fs = {}
for i = 1, 3 do fs[i] = function() return 1 end end
print(fs[1] == fs[2], fs[2] == fs[3], rawequal(fs[1], fs[3]))
print((function() end) == (function() end))
local t = {}
for i = 1, 3 do t[function() end] = i end
local n = 0
for _ in pairs(t) do n = n + 1 end
print(n)
