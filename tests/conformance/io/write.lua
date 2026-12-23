-- file:write and io.write: strings and numbers as %.14g, the result, append and update modes, seek, setvbuf, flush,
-- failures and errors; and print and io.write interleaving on the standard output. Contents are quoted by quote(), as
-- 5.1's %q writes them, not by %q, whose escapes LuaJIT changes (add-luajit-extensions 1.3).

local function try(f, ...)
  print(pcall(f, ...))
end
local escapes = { ['"'] = '\\"', ["\\"] = "\\\\", ["\n"] = "\\\n", ["\r"] = "\\r", ["\0"] = "\\000" }
local function quote(s) return '"' .. s:gsub('[%z"\\\n\r]', escapes) .. '"' end

local function contents(name)
  local f = assert(io.open(name, "rb"))
  local s = f:read("*a")
  f:close()
  return s
end

-- Values and the result.
local f = assert(io.open("w.txt", "w"))
print(f:write("a", 1, 2.5, 1e100, -0.0, 1 / 0, -1 / 0, 2 ^ 53, 0.1, "", "\0\255\r\n"))
print(f:write())
f:close()
print(quote(contents("w.txt")))

-- No line-ending translation: text and binary modes are the same bytes.
f = assert(io.open("t.txt", "w"))
f:write("a\nb\r\nc")
f:close()
f = assert(io.open("t.txt", "rb"))
print(f:read("*a"):byte(1, -1))
f:close()

-- Positions: seek, results and errors.
f = assert(io.open("s.txt", "w+"))
print(f:write("hello world"))
print(f:seek(), f:seek("set", 1), f:seek("end"), f:seek("cur", -1), f:seek("set"))
print(f:seek("set", -5))
print(f:seek("end", 10))
print(f:seek("cur", 1.9), f:seek("cur", -1.9))
f:seek("set", 6)
f:write("WORLD")
f:seek("set")
print(f:read("*a"))
f:seek("set", 20)
f:write("!")
f:seek("set")
local s = f:read("*a")
print(#s, s:byte(12, -1))
try(function() return f:seek("foo") end)
try(function() return f:seek(1) end)
try(function() return f:seek("set", "x") end)
print(f:setvbuf("no"), f:setvbuf("full", 1024), f:setvbuf("line"))
try(function() return f:setvbuf("xx") end)
try(function() return f:setvbuf() end)
print(f:flush())
f:close()

-- Writing after reading and reading after writing, with a seek between.
f = assert(io.open("s.txt", "r+"))
print(f:read(5))
f:seek("cur")
f:write("_")
f:seek("cur")
print(f:read(5))
f:close()
print(quote(contents("s.txt")))

-- Append modes write at the end, wherever the position is.
f = assert(io.open("a.txt", "w"))
f:write("abc")
f:close()
f = assert(io.open("a.txt", "a"))
print(f:seek())
f:write("1")
print(f:seek())
print(f:seek("set", 0))
f:write("2")
print(f:seek())
f:close()
f = assert(io.open("a.txt", "a+"))
print(f:read(2))
f:write("3")
f:seek("set", 1)
print(f:read("*a"))
f:seek("set", 0)
f:write("4")
f:seek("set")
print(f:read("*a"))
f:close()

-- Writing a file not open for writing.
f = assert(io.open("a.txt", "r"))
print(f:write("x"))
print(f:write(""))
print(f:write("x", "y"))
f:close()
print(contents("a.txt"))

-- Argument errors: every value is checked, even after a failure.
f = assert(io.open("e.txt", "w"))
try(function() return f:write({}) end)
try(function() return f:write("a", nil) end)
try(function() return f:write("a", true) end)
try(function() return io.write("a", {}) end)
f:close()
print(contents("e.txt"))

-- The standard output: print and io.write interleave, and so do io.stdout and io.output().
print("a")
io.write("b")
print("c")
io.stdout:write("d", 1, "\n")
io.output():write("e\n")
print(io.write("f\n"))
print(io.stdout:write(""))
print(io.stdout:flush(), io.flush())
print(io.stdout:setvbuf("no"))
