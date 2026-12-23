-- One weak table per link, all held.
root = {} T = {}
local k = root
for i = 1, N do local n = {} T[i] = setmetatable({}, {__mode = "k"}) T[i][k] = n; k = n end
