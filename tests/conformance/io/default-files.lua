-- io.input, io.output, io.close, io.read, io.write, io.lines and io.flush on the default files, and io.tmpfile.
-- The script never reads the standard input, which the runner leaves empty and the recorder inherits.

local function try(f, ...)
  print(pcall(f, ...))
end

local function contents(name)
  local f = assert(io.open(name, "rb"))
  local s = f:read("*a")
  f:close()
  return s
end

print(io.input() == io.stdin, io.output() == io.stdout)

-- A named output: io.write goes there, io.close closes it, and then the defaults are closed files.
print(io.type(io.output("out.txt")))
print(io.output() ~= io.stdout)
print(io.write("hello", 1, "\n"))
print(io.flush())
print(io.close())
print(io.type(io.output()))
try(function() return io.write("x") end)
try(function() return io.flush() end)
try(function() return io.close() end)
print(io.output(io.stdout) == io.stdout)
print(contents("out.txt"))

-- A named input.
print(io.type(io.input("out.txt")))
print(io.read())
print(io.read("*a"))
print(io.read())
print(io.read("*a"))
for line in io.lines() do print("never", line) end
io.input():close()
try(function() return io.read() end)
try(function() return io.lines() end)
print(io.type(io.input()))

-- A handle as the default.
local f = assert(io.open("out.txt"))
print(io.input(f) == f)
print(io.read("*n"))
for line in io.lines() do print("line", line) end
print(io.type(f))
f:close()
local g = assert(io.open("g.txt", "w"))
print(io.output(g) == g)
io.write("via default")
print(io.close(g), io.type(g))
print(io.output(io.stdout) == io.stdout)
print(contents("g.txt"))

-- io.input and io.output with names that can't open, a number, and not files.
try(function() return io.input("missing.txt") end)
try(function() return io.output("no/such/dir.txt") end)
try(function() return io.input({}) end)
try(function() return io.output(true) end)
try(function() return io.input(f) end)
try(function() return io.output(f) end)
print(io.type(io.output(12)))
io.write(3.5)
io.close()
io.output(io.stdout)
print(contents("12"))
print(io.input(nil) == io.input(), io.output(nil) == io.stdout)

-- io.tmpfile: read and write, closed as any file.
local t = io.tmpfile()
print(io.type(t))
print(t:write("abc", 12))
print(t:seek("set"))
print(t:read("*a"))
print(t:seek("set", 1), t:read(1))
print(t:close(), io.type(t))
try(function() return t:read() end)

-- The standard files: stdin can't be written, stdout and stderr can't be read.
print(io.stdin:write("x"))
print(io.stdout:read())
print(io.stderr:read("*a"))
print(io.stderr:write(""))
