-- needs: debug
-- pending: add-luajit-extensions 3.6 (getinfo's nparams, isvararg and metamethod names)
-- debug.getinfo's LuaJIT 2.1 additions, moved from debug/getinfo.lua and debug/coroutines.lua (add-luajit-extensions
-- 1.3): "u" gives nparams and isvararg, and a function called as a metamethod has namewhat "metamethod".
local function show(t)
  print(t.name, t.namewhat, t.nparams, t.isvararg)
end

show(debug.getinfo(1, "nu"))
show(debug.getinfo(function(a, b, ...) end, "u"))
show(debug.getinfo(function(a) end, "u"))
show(debug.getinfo(print, "u"))
local mt = setmetatable({}, {__index = function() show(debug.getinfo(1, "nu")) return 1 end})
local _ = mt.x
