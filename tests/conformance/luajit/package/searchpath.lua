-- needs: package
-- package.searchpath (LuaJIT 2.1, from Lua 5.2; add-luajit-extensions 3.6): candidates built as require's Lua loader
-- builds them, found through the module source (the script's fixtures), and package.loadlib's "*", which loads no
-- library here either.
print(type(package.searchpath))
print(package.searchpath("lib.a", "?.lua"))
print(package.searchpath("b", "?.lua"))
print(package.searchpath("lib.a", "x/?.lua;?.lua;y/?.lua"))
print(package.searchpath("lib.sub", "?.lua;?/init.lua"))
print(package.searchpath("lib.missing", "?.lua;?/init.lua;??.x"))
print(package.searchpath("lib_a", "?.lua", "_"))
print(package.searchpath("lib_a", "?.lua", "_", "/"))
print(package.searchpath("lib.a", "?.lua", "", "/"))
print(package.searchpath("lib.a", ";;?.lua;;"))
print(package.searchpath("a", "lib/?.lua"))
print(package.searchpath("x", ""))
print(package.searchpath("a.b.c", "?", "a.b", "XY"))
print(package.searchpath("a..b", "?", ".", ""))
print(package.searchpath("aaa", "?", "aa", "b"))
print(package.searchpath(5, "?.lua"))
print(package.searchpath("lib.a", "?.lua", ".", "%"))
print(pcall(package.searchpath, "x"))
print(pcall(package.searchpath, "x", "?", {}))
print(pcall(package.searchpath, {}, {}, {}, {}))
-- The path require uses finds the same file (set here: the default paths differ).
package.path = "?.lua"
print(package.searchpath("lib.a", package.path), require("lib.a"))
print(package.loadlib("lib", "*") == nil)
print(select("#", package.loadlib("lib", "*")))
