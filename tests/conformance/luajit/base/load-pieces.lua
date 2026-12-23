-- load's extensions with a reader function (LuaJIT 2.1): the mode is decided by the first byte, before more is read; a
-- binary chunk is read as far as its header; and a byte-order mark is skipped only when the first piece holds it.
local function try(mode, ...)
  local n, pieces = 0, { ... }
  local f, message = load(function() n = n + 1 return pieces[n] end, "=c", mode)
  print(mode, type(f), message, n)
  return f
end
try("b", "return", " 1")
try("t", "\27", "Lua", "x")
try("b", "\27", "Lua", "Q", "x", "y")
try("bt", "\27", "Lua", "Q", "x", "y")
try("t", "x", " ", "=", " ", "=", " ", "1")
print(try("t", "\239\187\191return 1")())
print(try("t", "\239\187\191", "return 2")())
print(try("t", "\239\187\191")())
try("t", "\239", "\187", "\191", "return 3")
try("t", "\239\187", "\191return 4")
try("t", "x = '", "\\x4", "z'", "y")
print(try("t", "return '", "\\x4", "1\\u{4", "2}\\z ", "  \n ", "c', 0b1", "01, 0x1", "p-", "1")())
print(try("t", "goto ", "done ", "do return end :", ":", "done:", ": return 5")())
