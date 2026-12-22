-- pending: add-luajit-extensions 3.3 (load of a string; loadstring is load)
-- load takes a string or a reader, and loadstring is the same function (LuaJIT 2.1, from Lua 5.2), moved from
-- base/load.lua and base/names.lua (add-luajit-extensions 1.3), where 5.1's load wants a function and loadstring a
-- string. Task 3.3 adds the mode and environment arguments here.
local function try(...) print(pcall(...)) end

print(loadstring == load)
print(load("return 1 + 1")())
print(load("x =", "=named"))
try(load, "string")
try(loadstring)
try(loadstring, {})
try(function() loadstring() end)
