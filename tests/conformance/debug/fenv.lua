-- needs: debug
-- debug.getfenv, setfenv and getregistry (§5.9): any function, other objects, level 0 refused.
local function u() return x end
print(debug.getfenv(u) == _G, debug.getfenv(print) == _G)
print(debug.getfenv(1), debug.getfenv("s"), debug.getfenv({}), debug.getfenv(nil), debug.getfenv(true))
print(pcall(debug.getfenv))
local e = {x = "from e"}
print(debug.setfenv(u, e) == u, debug.getfenv(u) == e, u())
print(pcall(debug.setfenv, 0, {}))
print(pcall(debug.setfenv, 1, {}))
print(pcall(debug.setfenv, {}, {}))
print(pcall(debug.setfenv, "s", {}))
print(pcall(debug.setfenv, u))
print(pcall(debug.setfenv, u, 1))
local r = debug.getregistry()
print(type(r), r == debug.getregistry())
r.mine = "kept"
print(debug.getregistry().mine)
