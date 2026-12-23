-- A chain through debug.upvalueid: variable -> id -> its metatable -> the next closure -> its variable.
local function make() local x = {} return function() return x end end
root = make()
local f = root
for i = 1, N do local g = make() debug.setmetatable(debug.upvalueid(f, 1), {g}) f = g end
