-- io.open: modes as glibc's fopen reads them, failures as nil, message and code, handles, io.type, tostring, close
-- and the closed-file errors. The path policy, directories and the open-file limit are in IoLibraryTests: PUC-Rio
-- has no policy, and its limit is the process's. Modes are quoted by quote(), as 5.1's %q writes them, not by %q, whose
-- escapes LuaJIT changes (add-luajit-extensions 1.3).

local function try(f, ...)
  print(pcall(f, ...))
end
local escapes = { ['"'] = '\\"', ["\\"] = "\\\\", ["\n"] = "\\\n", ["\r"] = "\\r", ["\0"] = "\\000" }
local function quote(s) return '"' .. s:gsub('[%z"\\\n\r]', escapes) .. '"' end

-- Every mode on a missing file: read modes fail, write and append modes create it.
local modes = { "r", "w", "a", "r+", "w+", "a+", "rb", "wb", "ab", "r+b", "rb+", "w+b", "wb+", "a+b", "ab+",
  "rt", "wt", "rw", "rz", "r+x", "w++", "rbb", "r b", "we", "r,ccs=utf8", "rbbbbbb+",
  "", "x", "b", "+", "bb", "R", "W", " r", "r\0+" }
for i, m in ipairs(modes) do
  local name = "m" .. i .. ".txt"
  local f, message, code = io.open(name, m)
  print(quote(m), io.type(f), message, code)
  if f then
    print("", f:write("x"), f:close())
  end
end

-- What the update modes allow: "rbbbbbb+" has its "+" past the sixth character, so it's plain "r".
local f = assert(io.open("u.txt", "w"))
f:write("abc")
f:close()
for _, m in ipairs({ "r", "r+", "rbbbbb+", "rbbbbbb+", "a", "a+" }) do
  f = assert(io.open("u.txt", m))
  print(m, f:read("*a"), f:write(""), f:close())
end

-- Exclusive creation.
print(io.type(io.open("new.txt", "wx")))
print(io.open("new.txt", "wx"))
print(io.open("new.txt", "ax"))
print(io.type(io.open("new.txt", "rx")))

-- Failures.
print(io.open("missing.txt"))
print(io.open("missing.txt", "r+"))
print(io.open("no/such/dir.txt", "w"))
print(io.open("u.txt/x", "w"))
print(io.open(12))
try(function() return io.open() end)
try(function() return io.open({}) end)
try(function() return io.open("u.txt", {}) end)
print(io.open("u.txt", nil) ~= nil)

-- io.type and tostring.
f = assert(io.open("u.txt"))
print(io.type(f), io.type(io.stdout), io.type(io.stdin), io.type(io.stderr))
print(io.type(1), io.type({}), io.type(nil), io.type("file"))
try(function() return io.type() end)
print(tostring(f):match("^file %(0x%x+%)$") ~= nil, tostring(io.stdout):match("^file %(0x%x+%)$") ~= nil)
print(tostring(f) == tostring(f), tostring(f) ~= tostring(io.stdout))
print(f:close(), io.type(f), tostring(f))

-- The handles' metatable: its own __index, with the methods.
local meta = getmetatable(io.stdout)
local keys = {}
for k in pairs(meta) do keys[#keys + 1] = k end
table.sort(keys)
print(table.concat(keys, " "))
print(meta.__index == meta, getmetatable(f) == meta)
keys = {}
-- Without popen, which looah never has and Ubuntu's lua5.1 has (IoLibraryTests checks it is nil).
for k in pairs(io) do if k ~= "popen" then keys[#keys + 1] = k end end
table.sort(keys)
print(table.concat(keys, " "))

-- A closed file can only be closed... not even that.
try(function() return f:read() end)
try(function() return f:write("x") end)
try(function() return f:lines() end)
try(function() return f:seek() end)
try(function() return f:flush() end)
try(function() return f:setvbuf("no") end)
try(function() return f:close() end)
try(function() return io.close(f) end)
try(function() return io.input(f) end)
try(function() return io.output(f) end)

-- Not a file.
try(function() return io.stdout.write(1, "x") end)
try(function() return io.stdout.read({}) end)
try(function() return io.close(nil) end)
try(function() return io.close(1) end)
try(function() return meta.__tostring({}) end)
print(meta.__gc(io.stdout), io.type(io.stdout))
f = assert(io.open("u.txt"))
print(meta.__gc(f), io.type(f))

-- Standard files can't be closed, and stay open.
print(io.stdout:close())
print(io.stdin:close())
print(io.stderr:close())
print(io.close(io.stdout))
print(io.type(io.stdout))
