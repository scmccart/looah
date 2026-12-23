-- Honest: 100,000-entry-style object -> data table, filled, then read 20 times over.
O, D = {}, setmetatable({}, {__mode = "k"})
for i = 1, N do local o = {} O[i] = o; D[o] = {i} end
local s = 0
for r = 1, 20 do for i = 1, N do s = s + D[O[i]][1] end end
return s
