-- pending: add-luajit-extensions 3.6 (lines with io.read's formats)
-- file:lines's iterator reads as file:read does (LuaJIT 2.1, from Lua 5.2), so at the end of the file it returns one
-- nil where 5.1 returns nothing; io.lines(name) still returns nothing as it closes the file. Moved from io/lines.lua
-- (add-luajit-extensions 1.3); task 3.6 adds the formats here.
local f = assert(io.open("a.txt", "wb"))
f:write("one\n")
f:close()

f = assert(io.open("a.txt"))
local it = f:lines()
print(it())
print(select("#", it()))
f:close()
local named = io.lines("a.txt")
print(named())
print(select("#", named()))
