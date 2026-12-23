local keys = {}
for i = 1, N do keys[i] = MODE == "random" and 2 ^ 52 + i * 65537 or 2 ^ 52 + i * 4294967297 end
START()
local t, s = {}, 0
for i = 1, N do t[keys[i]] = i end
for i = 1, N do s = s + t[keys[i]] end
return s
