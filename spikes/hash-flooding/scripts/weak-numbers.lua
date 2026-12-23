local keys = {}
for i = 1, N do keys[i] = MODE == "random" and i / 7 or 1 + i * 4294967297 / 2 ^ 52 end
START()
local w, s = setmetatable({}, {__mode = "k"}), 0
for i = 1, N do w[keys[i]] = i end
for i = 1, N do s = s + w[keys[i]] end
return s
