-- Not a collision attack: a table with one free node, where each new key after a removal rehashes everything.
local size = 2 ^ 16
local t = {}
for i = 1, size - 1 do t["k" .. i] = i end
local new = {}
for i = 1, N + 1 do new[i] = "n" .. i end
t[new[1]] = 1
START()
for i = 1, N do t[new[i]] = nil; t[new[i + 1]] = i end
return N
