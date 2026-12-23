-- A traversal alone: each step looks the last key up.
local t = {}
for i = 1, N do t[MODE == "random" and i / 7 or 1 + i * 4294967297 / 2 ^ 52] = i end
START()
local n = 0
for _ in pairs(t) do n = n + 1 end
return n
