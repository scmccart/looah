-- A short chain, multiplied by a big honest table of object -> number.
root = {} H = setmetatable({}, {__mode = "k"})
local k = root
for i = 1, 200 do local n = {} H[k] = n; k = n end
T = {} D = setmetatable({}, {__mode = "k"})
for i = 1, N do T[i] = {} D[T[i]] = i end
