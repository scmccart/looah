-- file:read and io.read: every format, results at the end of the file, counts, *n on what fscanf("%lf") accepts and
-- rejects (and how much it takes), reads across the 4 KB buffer, and the argument errors. Text is quoted by quote(), as
-- 5.1's %q writes it, not by %q, whose escapes LuaJIT changes (add-luajit-extensions 1.3). Formats without "*" ("x", "5")
-- moved to luajit/io/read.lua (add-luajit-extensions 3.6): LuaJIT reads them as formats, so their error differs.
local escapes = { ['"'] = '\\"', ["\\"] = "\\\\", ["\n"] = "\\\n", ["\r"] = "\\r", ["\0"] = "\\000" }
local function quote(s) return '"' .. s:gsub('[%z"\\\n\r]', escapes) .. '"' end

local function make(s)
  local f = assert(io.open("d.txt", "wb"))
  f:write(s)
  f:close()
  return assert(io.open("d.txt", "rb"))
end

local function try(f, ...)
  print(pcall(f, ...))
end

-- The spec's example, then the end of the file.
local f = make("12.5 x\nline2\n")
print(f:read("*n", 1, "*l", "*l", "*l", "*a"))
print(quote(f:read("*a")), f:read("*l"), f:read(1), f:read(0), f:read("*n"), f:read())
f:close()

-- Lines: empty ones, a last one without a newline, and no line at all.
f = make("\n\nlast")
print(f:read(), f:read(), f:read(), f:read())
f:close()
f = make("")
print(f:read(), f:read("*a"), f:read(0), f:read(5))
f:close()

-- A failed format ends the reading: one nil and nothing after it.
f = make("abc\ndef")
print(select("#", f:read("*l", "*n", "*l")))
print(f:read(0), f:read(-1))
f:close()
f = make("abc")
print(select("#", f:read("*l", "*l", "*l")))
f:close()

-- Counts: truncated, negative and NaN read everything, 0 tests for the end.
f = make("abcdefgh")
print(f:read(2.9), f:read(0), f:read(1, 2, 3), f:read(0 / 0), f:read(0))
f:close()
f = make("abc")
print(f:read(100), f:read(100))
f:close()
f = make("abc")
print(f:read("*line"), f:read("*all"), f:read("*number"))
f:close()

-- Bytes are bytes: zero bytes and high bytes, by count and by *a.
f = make("a\0b\255\r\n")
local s = f:read(3)
print(#s, s:byte(1, -1))
s = f:read("*a")
print(#s, s:byte(1, -1))
f:close()

-- Across the buffer: a long line, a count spanning buffers, and a number on the boundary.
f = make(string.rep("x", 10000) .. "\n" .. string.rep("y", 9000) .. "z")
local line = f:read()
print(#line, line:sub(1, 3))
s = f:read(5000)
print(#s, f:read(1), #f:read("*a"))
f:close()
f = make(string.rep(" ", 4093) .. "12345.75 6")
print(f:read("*n", "*n"))
f:close()
f = make(string.rep("a", 4095) .. "\n" .. "b")
print(#f:read(), f:read())
f:close()

-- *n: what fscanf("%lf") takes, the number, and what it leaves.
local cases = {
  "12", "  \t\n 12", "\v\f\r12", "-12", "+12", "- 12", "-", "+", ".", ".5", "5.", "+.5", "1e5", "1e05", "1.5e+05",
  "1E-2x", "1e", "1e+", "1ex", "1e+x", "12ee", "1e5.5", "1.5.5", "1..2", "00012", "0.x", "1.x", "-.x", ".x", ".e1",
  "0x", "0X", "0x1A", "0X1p4", "0x.8", "0x1.", "0x.", "0x.p1", "0x.x", "0x1p", "0x1px", "0x1p+x", "0xg", "0xp1",
  "0x1g", "0x1e", "-0x10", "+0x1.8", "0x1.8p1", "0x1P-2", "0x0p0", "0x1.8p+1z", "-0xx", "00x1", "0x0x1", "0x+1",
  "inf", "-inf", "Inf", "infinity", "INFINITY", "infinityx", "infx", "infinit", "infin", "infinix", "infix",
  "in", "inx", "i", "ix", "-ix", "i n f", "- inf", "-infx",
  "nan", "NaN", "nAn", "nanx", "nana", "nan(123)", "nan()", "nan(_Z9)", "nan(1)x", "nan)", "nan(12", "nan(",
  "nan(x", "nan(12 x", "nan(a b)", "n", "nx", "nax", "n a", "-nx",
  "abc", "", "  ", "1,5", "12abc", "1_000", "--1", "+-1", "e5", "0e", "0e5", "0b1", "1e0x", "\0001", "\2551",
  "1\255", "1\n2", "-0", "1e500", "-1e500", "1e-400", "1e-5000x", "4.9e-324", "2.4e-324", "9007199254740993",
  "0.1234567890123456789012345", "123456789012345678901234567890", "0x1p99999", "0x" .. string.rep("f", 300),
  string.rep("1", 5000) .. "x",
}
for _, text in ipairs(cases) do
  f = make(text)
  local value = f:read("*n")
  print(quote(text):sub(1, 32), value, quote(f:read("*a")):sub(1, 32))
  f:close()
end
f = make("1 2 3\n4")
print(f:read("*n", "*n", "*n", "*n", "*n"))
f:close()
f = make("1 x 3")
print(f:read("*n", "*n", "*n"))
print(f:read("*a"))
f:close()

-- A file not open for reading: nil and EBADF, after the formats are checked.
f = assert(io.open("w.txt", "w"))
print(f:read())
print(f:read("*a"))
print(f:read(0))
print(f:read("*n", "*l"))
try(function() return f:read("*x") end)
f:close()

-- Argument errors.
f = make("abc")
try(function() return f:read("*") end)
try(function() return f:read("*x") end)
try(function() return f:read({}) end)
try(function() return f:read(true) end)
try(function() return f:read(1, "*z") end)
print(f:read(1))
try(function() return io.read("*q") end)
f:close()
