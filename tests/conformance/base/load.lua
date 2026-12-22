-- load, loadstring, getfenv, setfenv. Binary chunks are refused, unlike PUC-Rio (safe by default), so
-- LibraryTests checks them instead. load of a string, and loadstring's argument errors, are in luajit/base/load.lua,
-- since LuaJIT's load takes a string and loadstring is load (add-luajit-extensions 1.3).
local function try(...) print(pcall(...)) end

print(loadstring("return 1 + 1")())
print(loadstring("return ...")(1, 2))
print(loadstring("syntax error here"))
print(loadstring("x = ", "=custom"))
print(loadstring("x = ", "chunk"))
print(loadstring("error('in chunk')", "=named") and pcall(loadstring("error('in chunk')", "=named")))
print(pcall(loadstring("error('in chunk')")))

local pieces = { "return ", "1 ", "+ ", "41" }
local i = 0
print(load(function() i = i + 1; return pieces[i] end)())
print(type(load(function() return nil end)))
print(select('#', load(function() return nil end)))
print(load(function() return nil end)())
i = 0
print(load(function() i = i + 1; return i == 1 and "x =" or nil end, "=pieces"))
-- Through pcall, so the stand-alone interpreter's traceback handler doesn't see the reader's error.
print(pcall(load, function() error("reader failed") end))
print(type(select(3, pcall(load, function() error({}) end))))
print(pcall(load, function() return {} end))
i = 0
print(load(function() i = i + 1; return i == 1 and 7 or nil end, "=number"))
i = 0
print(load(function() i = i + 1; return i == 1 and "return " or i == 2 and 7 or nil end)())
i = 0
print(load(function() i = i + 1; if i == 1 then return "return 'num'" end; return "" end)())
try(load)

local env = { print = print, x = "from env" }
x = "from globals"
local f = loadstring("return x")
print(f(), getfenv(f) == _G)
print(setfenv(f, env) == f, f(), getfenv(f) == env)
print(getfenv() == _G, getfenv(0) == _G, getfenv(1) == _G, getfenv(print) == _G)
local function getlevel() return getfenv(2) end
local function inenv() local e = getlevel(); return e end
setfenv(inenv, env)
print(inenv() == env)
try(getfenv, -1)
try(getfenv, 50)
try(getfenv, "x")
try(setfenv, print, {})
try(setfenv, f)
try(setfenv, f, 1)
try(setfenv, 50, {})
try(setfenv, -1, {})
local function settop() setfenv(2, env) end
local function victim() settop(); return x end
print(victim())
local function tail() return getfenv(2) end
local function viatail() return tail() end
try(viatail)
