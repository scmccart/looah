-- file:lines and io.lines: lines without their newlines, the end, closing a named file at its end, and the errors.
-- How many values file:lines's iterator returns at the end is in luajit/io/lines.lua: LuaJIT's iterator reads with
-- io.read's formats and returns its nil (add-luajit-extensions 1.3).

local function make(name, s)
  local f = assert(io.open(name, "wb"))
  f:write(s)
  f:close()
end

local function try(f, ...)
  print(pcall(f, ...))
end

make("a.txt", "one\ntwo\n\nfour")
make("e.txt", "")

-- io.lines(name): every line, then the iterator closes the file.
for line in io.lines("a.txt") do io.write("[", line, "]") end
print()
local it = io.lines("a.txt")
print(it(), it(), it(), it())
print(select("#", it()))
try(function() return it() end)
for line in io.lines("e.txt") do print("never", line) end

-- file:lines(): the file stays open at the end, and the iterator ends with it.
local f = assert(io.open("a.txt"))
print(f:read())
for line in f:lines() do io.write("<", line, ">") end
print()
print(io.type(f), f:read(), f:read("*a"))
local again = f:lines()
print((again()))
f:seek("set", 4)
print(again())
f:close()
try(function() return again() end)

-- Reading and iterating share the position.
f = assert(io.open("a.txt"))
local lines = f:lines()
print(lines(), f:read(1), lines(), f:read("*a"))
f:close()

-- Long lines and a last line without a newline, across the 4 KB buffer.
make("long.txt", string.rep("a", 5000) .. "\n" .. string.rep("b", 4096) .. "\n\n" .. string.rep("c", 3))
for line in io.lines("long.txt") do io.write(#line, " ") end
print()

-- Errors.
try(function() return io.lines("missing.txt") end)
try(function() return io.lines(nil) end)
try(function() return io.lines({}) end)
try(function() return f:lines() end)
try(function() return io.stdout.lines(1) end)

-- A file not open for reading.
f = assert(io.open("w.txt", "w"))
try(function() return f:lines()() end)
f:close()
