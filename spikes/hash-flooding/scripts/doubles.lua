local keys = {}
for i = 1, N do keys[i] = MODE == "random" and i / 7 or 1 + i * 4294967297 / 2 ^ 52 end
START()
local t, s = {}, 0
for i = 1, N do t[keys[i]] = i end
for i = 1, N do s = s + t[keys[i]] end
return s
