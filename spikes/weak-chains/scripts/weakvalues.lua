O, D = {}, setmetatable({}, {__mode = "v"})
for i = 1, N do local o = {} O[i] = o; D[i] = o end
local s = 0
for r = 1, 20 do for i = 1, N do if D[i] == O[i] then s = s + 1 end end end
return s
