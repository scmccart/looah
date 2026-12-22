-- The recording path itself (add-luajit-extensions 1.1, 1.2): plain Lua 5.1 that LuaJIT 2.1 and PUC-Rio run alike,
-- recorded from LuaJIT, so the runner reads a .luajit header and reports an uncaught error as luajit.c does.
local t = {}
for i = 1, 5 do t[#t + 1] = i * i end
print(table.concat(t, " "), #t, type(t), 7 / 2, 2 ^ 10, "a" .. "b")
print(pcall(error, "caught"))
error("uncaught")
