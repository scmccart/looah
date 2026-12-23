-- load takes a string or a reader, and loadstring behaves as load (LuaJIT 2.1, from Lua 5.2), moved from
-- base/load.lua and base/names.lua (add-luajit-extensions 1.3), where 5.1's load wants a function and loadstring a
-- string. LuaJIT's loadstring is a function of its own. load, loadstring and loadfile take a mode and an environment
-- (add-luajit-extensions 3.3); looah loads no bytecode, so a binary chunk is refused under every mode.
local function try(...) print(pcall(...)) end

print(loadstring == load)
print(load("return 1 + 1")())
print(load("x =", "=named"))
try(load, "string")
try(loadstring)
try(loadstring, {})
try(function() loadstring() end)
print(load(5))
print(type(loadstring(function() return nil end)))

-- The environment: a table becomes the function's, anything else is ignored.
local env = { x = 4 }
local f = load("x = x + 1 return x", "=c", "t", env)
print(f(), env.x, x)
print(getfenv(f) == env)
print(load("return x", "=c", nil, { x = 7 })())
print(loadstring("return x", nil, nil, { x = 8 })())
print(getfenv(load("return 1", "=c", "t", 5)) == _G)
print(getfenv(load("return 1", "=c", "t", nil)) == _G)
local proxy = setmetatable({}, { __index = function(_, k) return k .. "!" end })
print(load("return y", "=c", "bt", proxy)())
local pieces = { "return ", "z" }
local i = 0
print(load(function() i = i + 1 return pieces[i] end, "=r", "t", { z = "read" })())

-- Modes: text needs "t", and a binary chunk "b"; unknown letters are allowed, and a number is its text.
print(load("return 1", "=c", "b"))
print(load("return 1", "=c", ""))
print(load("return 1", "=c", 5))
print(load("return 1", "=c", "tb")())
print(load("return 1", "=c", "xt")())
print(load("\27Lua", "=c", "t"))
print(load("\27Lua", "=c", "b"))
print(load("\27Lua", "=c", "bt"))
print(load("\27Lua", "@file.lua", "b"))
print(load("\27Lua", "plain", "b"))
print(load("\27Lua", nil, "b"))
print(load("", "=c", "b"))
print(load("", "=c", "t")())
print(load(function() return nil end, "=c", "b"))
print(load(function() return nil end, nil, "b"))
local reads = 0
print(load(function() reads = reads + 1 return reads == 1 and "return 1" or nil end, "=r", "b"))
print(reads)
reads = 0
print(load(function() reads = reads + 1 return reads == 1 and "\27" or nil end, "=r", "b"))
print(reads)
print(load("syntax(", "=c", "t"))
try(load, "x", {})
try(load, "x", "c", {})
try(load, nil, "c", "t")
