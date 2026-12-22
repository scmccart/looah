-- loadfile and dofile (§5.1) over the files beside the script: the chunk name, arguments, results, a "#" first line,
-- syntax errors, missing files and directories, and standard input with no name.
local f = loadfile("ok.lua")
print(type(f), f("a", "b"))
print(dofile("ok.lua"))
print(select("#", dofile("ok.lua")))

-- The chunk runs in the globals, and is a new function each time.
print(loadfile("ok.lua") ~= loadfile("ok.lua"), getfenv(loadfile("ok.lua")) == _G)

-- A first line starting with # is skipped, keeping the line numbers.
print(pcall(dofile, "shebang.lua"))
print(pcall(loadfile("hashonly.lua")))

-- Errors: loadfile returns them, dofile raises them as they are.
print(loadfile("syntax.lua"))
print(pcall(dofile, "syntax.lua"))
print(loadfile("nope.lua"))
print(pcall(dofile, "nope.lua"))
print(loadfile("dir"))
print(pcall(dofile, "dir"))
print(pcall(dofile, "raises.lua"))
print(pcall(function() return dofile("raises.lua") end))

-- Numbers are file names; other values are bad arguments.
print(type(loadfile(12)), loadfile(12)())
print(pcall(loadfile, {}))
print(pcall(dofile, true))

-- Without a name: standard input, once.
local stdin = loadfile()
print(type(stdin), stdin and stdin("x"))
print(type(loadfile()), dofile())
