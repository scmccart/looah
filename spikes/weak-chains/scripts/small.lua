-- Honest: many small weak tables, each with one object value, and values overwritten.
local o = {}
for i = 1, N do local t = setmetatable({}, {__mode = "k"}) t[o] = {} t[o] = {} t[o] = nil end
