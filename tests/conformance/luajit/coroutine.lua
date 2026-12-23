-- coroutine.isyieldable() (add-luajit-extensions 3.5, design D4): true exactly where a yield would succeed. Only the
-- points where looah's yields and LuaJIT's agree are here; CoroutineTests checks isyieldable against yield at every
-- point where looah differs from PUC-Rio.
local y = coroutine.isyieldable
print("main", y(), y(1, 2), select("#", y()))
print("main pcall", pcall(y))

local function inside(name, f) print(name, coroutine.wrap(f)()) end
inside("body", y)
inside("function", function() return y() end)
inside("pcall", function() return pcall(y) end)
inside("pcall function", function() return pcall(function() return y() end) end)
inside("xpcall", function() return xpcall(y, print) end)
inside("index", function() return setmetatable({}, { __index = function() return y() end }).x end)
inside("newindex", function()
  local r
  setmetatable({}, { __newindex = function() r = y() end }).x = 1
  return r
end)
inside("add", function() return setmetatable({}, { __add = function() return y() end }) + 1 end)
inside("call", function() return setmetatable({}, { __call = function() return y() end })() end)
inside("iterator", function()
  for v in function(_, i) if not i then return y() end end do return v end
end)
inside("gsub", function() return (string.gsub("a", "a", function() return tostring(y()) end)) end)
inside("sort", function()
  local r
  table.sort({ 2, 1 }, function(a, b) r = y() return a < b end)
  return r
end)
inside("nested", function() return coroutine.wrap(y)() end)
inside("resumed from gsub", function()
  return (string.gsub("a", "a", function() return tostring(coroutine.wrap(y)()) end))
end)
print("after", y())
