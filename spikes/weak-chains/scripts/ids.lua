-- A short chain, multiplied by objects whose tostring id (or newproxy record) needs a dependent handle.
root = {} H = setmetatable({}, {__mode = "k"})
local k = root
for i = 1, 200 do local n = {} H[k] = n; k = n end
T = {}
for i = 1, N do T[i] = {} tostring(T[i]) end
