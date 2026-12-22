-- pending: add-luajit-extensions 3.3 (assert's error objects)
-- assert raises its message as it is, of any type (LuaJIT 2.1, from Lua 5.3), moved from base/values.lua
-- (add-luajit-extensions 1.3), where 5.1 requires a string and raises "assertion failed!" for an explicit nil.
local t = {}
print(select(2, pcall(assert, false, t)) == t)
print(pcall(assert, false, nil))
print(pcall(assert, 1 == 2, nil))
print(select("#", pcall(assert, false, nil)))
print(type(select(2, pcall(assert, false, 42))), type(select(2, pcall(assert, false, true))))
