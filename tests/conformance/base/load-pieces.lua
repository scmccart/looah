-- load compiles as it reads: how many pieces it asks for, where it stops, and what the reader function may do. Errors go
-- through pcall, so the stand-alone interpreter's traceback handler doesn't see them.

-- A reader of the pieces, and how many times it was called.
local function reader(pieces)
  local n = 0
  return function() n = n + 1 return pieces[n] end, function() return n end
end
local function try(name, ...)
  local read, count = reader({ ... })
  local ok, f, message = pcall(load, read, "=c")
  print(name, ok, type(f), message, count())
  return f
end

-- To the end, and once more after an empty start.
try("nothing")
try("empty", "")
print(try("empty start", "", "return 1")())
print(try("one", "return 1")())
print(try("two", "return ", "1")())
print(try("ends early", "return 1", "", "x x")())
print(try("bytes", "r", "e", "t", "u", "r", "n", " ", "1", "2")())

-- No further than the first error: the token that is wrong, and the byte that ends it.
try("symbol", "*", "a", " ", "=", " 1")
try("operator", "x", " ", "=", " ", "=", " ", "1", "2")
try("name", "x ", "y", "y", " ", "z", "z")
try("keyword", "x = 1 e", "nd ", "x", "y")
try("number", "x = 4", "x", " ", "y")
try("string", "x = 'a", "b\n", "c'", "y")
try("escape", "x = '\\3", "00", "'", "y")
try("delimiter", "x = [=", "x", "]]", "y")
try("no loop", "break ", "x = 1", " y")
try("block", "do x = 1 ", ") ", "end")
try("in one piece", "x x ", "y")
try("unfinished string", "x = 'a", "b")
try("unfinished long string", "x = [[a", "b]")
try("unfinished comment", "--[[a", "b]", "=]")
try("unfinished block", "do", " ", "x = 1")

-- Tokens over the ends of pieces.
print(try("name", "return lo", "ad", "string")() == loadstring)
print(try("numbers", "return 1", "2", "34.", "5e", "-", "2, 0", "x1", "0")())
print(try("strings", "return 'a\\", "n", "b\\0", "6", "5c', [", "=", "[x]", "]y]", "=", "]")())
print(try("dots", "return 'a' .", ". 'b', ...")("c"))
print(try("operators", "return 1 =", "= 1, 1 ~", "= 1, 1 <", "= 1, 1 >", "= 2, 1 <", " 2")())
print(try("comments", "-", "-[", "[ x ]", "] return 1 -", "- 2\n + ", "3")())
try("lines", "x = 1\r", "\n", "\r", "\n\n", "\r", "y y")

-- What a piece may be.
print(try("numbers as pieces", "return ", 1, 2, ".", 5)())
try("a table", "x = 1 ", {}, " y")
try("a boolean", "x = 1 ", true)
try("a function", print)
try("after an error", "x x ", {})
print(load(function() return nil, "x" end)())
print(load(function() end)())
local once = true
print(load(function() if once then once = false return "return 1", "+ 1" end end)())

-- A reader that fails.
local function fail(...)
  local n, pieces = 0, { ... }
  print(pcall(load, function() n = n + 1 if n > #pieces then error("read " .. n, 0) end return pieces[n] end, "=c"))
end
fail()
fail("x = 1")
fail("x x")
fail("x x ")
print(select("#", pcall(load, function() error() end)), pcall(load, function() error() end))
local object = {}
print(select(3, pcall(load, function() error(object) end)) == object)
print(pcall(load, function() local x = nil; return x.y end))
print(pcall(load, error))
print(pcall(function() return load(function() return {} end) end))

-- The handler of the xpcall around load sees the reader's errors, but not the compiler's.
local function handler(message) return "handled: " .. tostring(message) end
local function handled(f) print(xpcall(f, handler)) end
handled(function() return load(function() error("failed", 0) end) end)
handled(function() return load(function() return {} end) end)
handled(function() return load(error) end)
handled(function() return load(function() return "x x" end) end)
handled(function() return pcall(load, function() error("failed", 0) end) end)
handled(function() return type(load(function() return pcall(error, "caught", 0) and "" or nil end)) end)
handled(function() local _, m = load(function() error("failed", 0) end) error(m, 0) end)
handled(function()
  return load(function()
    local _, m = load(function() error("inner", 0) end)
    error(m, 0)
  end)
end)
print(coroutine.resume(coroutine.create(function() return load(function() error("failed", 0) end) end)))

-- A yield can't leave the reader (the message is looah's own), but a coroutine may be one.
local co = coroutine.create(function()
  local f, message = load(function() coroutine.yield("out") end)
  return f, type(message)
end)
print(coroutine.resume(co))
print(coroutine.status(co))
print(load(coroutine.wrap(function()
  coroutine.yield("return ")
  coroutine.yield("'from a ")
  coroutine.yield("coroutine'")
  return nil
end))())

-- load inside a reader.
local inner
local outer = load(function()
  if inner then return nil end
  inner = load((reader({ "return ", "'inner'" })))
  return "return ..., 'outer'"
end)
print(outer(inner()))
local calls = 0
local function forever()
  calls = calls + 1
  local f, message = load(forever)
  error(message, 0)
end
print(pcall(load, forever))
print(calls > 100, calls < 1000)
print(load((reader({ "return ", "'still works'" })))())
