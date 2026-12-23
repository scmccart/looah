-- Honest: a memoisation cache with weak keys whose keys keep dying; at most 1,000 are alive.
local D, live = setmetatable({}, {__mode = "k"}), {}
for i = 1, N do local o = {} live[i % 1000] = o; D[o] = {i} end
return #live
