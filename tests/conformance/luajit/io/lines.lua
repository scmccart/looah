-- file:lines's iterator reads as file:read does (LuaJIT 2.1, from Lua 5.2), so at the end of the file it returns one
-- nil where 5.1 returns nothing; io.lines(name) still returns nothing as it closes the file. Moved from io/lines.lua
-- (add-luajit-extensions 1.3), and extended with formats by task 3.6.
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

f = assert(io.open("b.txt", "wb"))
f:write("a\nb\n12 34\nlast")
f:close()

-- Formats, with and without '*'.
for a, b in io.lines("b.txt", 1, "L") do io.write("[", a, "|", tostring(b), "]") end
print()
for l in io.lines("b.txt", "*L") do io.write(l) end
print()
f = assert(io.open("b.txt"))
for a, b, c in f:lines("l", "n", "n") do print(a, b, c) end
print(io.type(f))
f:close()
f = assert(io.open("b.txt"))
it = f:lines(2, "*l", "a")
print(it())
print(it())
print(it())
f:close()

-- A bad format is found when the iterator runs, numbered from 1.
it = io.lines("b.txt", "x")
print(pcall(it))
f = assert(io.open("b.txt"))
it = f:lines("l", {})
print(pcall(it))
f:close()

-- io.lines(nil, formats) reads the default input.
io.input("b.txt")
print(io.read("L", "n"))
for l in io.lines(nil, "L") do io.write("<", l, ">") end
print()
print(io.read("a") == "")
io.input():close()
