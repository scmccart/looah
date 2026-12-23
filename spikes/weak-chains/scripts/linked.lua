-- Each link's weak table is reachable only through the link before it.
root = {} H = setmetatable({}, {__mode = "k"})
local k, hold = root, H
for i = 1, N do local n, h = {}, setmetatable({}, {__mode = "k"}) hold[k] = {n, h}; k, hold = n, h end
