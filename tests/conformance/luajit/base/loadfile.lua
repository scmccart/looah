-- needs: loadfile
-- loadfile takes a mode and an environment, as load does (LuaJIT 2.1, from Lua 5.2; add-luajit-extensions 3.3).
local env = { x = 10 }
local f = loadfile("chunk.lua", "t", env)
print(f("arg"))
print(env.x, x)
print(getfenv(f) == env)
print(loadfile("chunk.lua", nil, { x = 1 })())
print(getfenv(loadfile("chunk.lua", "bt", 5)) == _G)
print(loadfile("shebang.lua", "t", { y = "after #!" })())
print(loadfile("chunk.lua", "b"))
print(loadfile("binary.out", "t"))
print(loadfile("binary.out", "b"))
print(loadfile("missing.lua", "b"))
print(pcall(loadfile, "chunk.lua", {}))
print(pcall(loadfile, {}, {}))
