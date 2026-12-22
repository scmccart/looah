-- needs: os
-- os.exit(true) exits successfully (LuaJIT 2.1, from Lua 5.2), where 5.1 raises "number expected, got boolean". Moved
-- from os/files.lua (add-luajit-extensions 1.3); the status the host's process port receives, and the close argument,
-- are in OsLibraryTests (add-luajit-extensions 3.6).
print("before exit")
print(pcall(os.exit, {}))
print(pcall(os.exit, "x"))
pcall(os.exit, true)
print("after exit")
