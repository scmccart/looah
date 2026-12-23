-- needs: package, loadfile
-- The files a thread loads get its environment (§2.9): loadfile, dofile and require.
local G = _G
name = "globals"
local e = setmetatable({name = "thread"}, {__index = G}) -- PUC-Rio's print looks tostring up there
print(dofile("chunk.lua"), loadfile("chunk.lua")())
setfenv(0, e)
print(dofile("chunk.lua"), loadfile("chunk.lua")(), getfenv(loadfile("chunk.lua")) == e)
print(require("mod").seen)
print(name, getfenv(1) == G)
setfenv(0, G)
print(dofile("chunk.lua"), require("mod").seen)
