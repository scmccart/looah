-- read's formats (LuaJIT 2.1, from Lua 5.2; add-luajit-extensions 3.6): "*L" keeps the newline, the '*' may be left
-- out, and only a format's first letter counts.
local f = assert(io.open("r.txt", "wb"))
f:write("a\nb\n12 34\nlast\n\nend")
f:close()

f = assert(io.open("r.txt"))
print(f:read("L"))
print(f:read("*L"))
print(f:read("n", "*n"))
print(f:read("L"))
print(f:read("Line"))
print(f:read("l"))
print(f:read("L"))
print(f:read("L"))
print(f:read("all"))
print(f:read("L"), f:read("l"), f:read("a"), f:read(1))
f:close()

f = assert(io.open("r.txt"))
local function try(...) print(pcall(f.read, f, ...)) end
try("x")
try("5")
try("")
try("*")
try("*x")
try({})
try(true)
try("l", "z")
f:close()

-- io.read takes the same formats.
io.input("r.txt")
print(io.read("L", "l", "n"))
print(io.read("number", "line"))
print(pcall(io.read, "q"))
io.input():close()

-- A line without a newline at the end.
f = assert(io.open("s.txt", "wb"))
f:write("x\r\ny")
f:close()
f = assert(io.open("s.txt"))
local a, b, c = f:read("L", "L", "L")
print(#a, b, c)
f:close()
