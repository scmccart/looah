-- needs: debug
-- debug.getinfo's LuaJIT 2.1 additions, moved from debug/getinfo.lua and debug/coroutines.lua (add-luajit-extensions
-- 1.3), and extended by task 3.6: "u" gives nparams and isvararg, and a function called as a metamethod by a Lua
-- instruction has namewhat "metamethod" and the event as its name.
local function show(t)
  print(t.name, t.namewhat, t.nparams, t.isvararg)
end

show(debug.getinfo(1, "nu"))
show(debug.getinfo(function(a, b, ...) end, "u"))
show(debug.getinfo(function(a) end, "u"))
show(debug.getinfo(print, "u"))
local mt = setmetatable({}, {__index = function() show(debug.getinfo(1, "nu")) return 1 end})
local _ = mt.x

local info = debug.getinfo(function(a, b, c) end)
print(info.nups, info.nparams, info.isvararg)
info = debug.getinfo(function(a, b, c) end, "S")
print(info.nparams, info.isvararg)
local function level(...) local t = debug.getinfo(1, "u") return t end
info = level(1, 2)
print(info.nparams, info.isvararg)
local function fixed(x, y) local t = debug.getinfo(1, "u") return t end
info = fixed()
print(info.nparams, info.isvararg)
-- A function that has "..." but uses only arg still takes varargs.
info = debug.getinfo(function(...) return arg end, "u")
print(info.nparams, info.isvararg)

-- Each event a Lua instruction calls a metamethod for.
local function here()
  local t = debug.getinfo(2, "n")
  print(t.name, t.namewhat)
end
local events = {}
for _, e in ipairs({ "__index", "__newindex", "__add", "__sub", "__mul", "__div", "__mod", "__pow", "__unm", "__len",
  "__concat", "__eq", "__lt", "__le", "__call" }) do
  events[e] = function() here() return true end
end
local a = setmetatable({}, events)
local b = setmetatable({}, events)
local _ = a.key
a.key = 1
_ = a + 1
_ = a - 1
_ = a * 1
_ = a / 1
_ = a % 1
_ = a ^ 1
_ = -a
_ = #a
_ = a .. "x"
_ = a == b
_ = a < b
_ = a <= b
_ = a(1)
print(pcall(function() local x = a.key end))
-- Called from .NET code, or through a function call, it isn't named as a metamethod.
print(rawequal(a, b), pcall(here))
local mt2 = { __index = function(t, k) return debug.getinfo(1, "n").namewhat end }
print(setmetatable({}, mt2).anything)
local globalsmt = setmetatable({}, { __index = function(t, k) here() return k end })
setfenv(1, globalsmt)
local _ = undefined_name
