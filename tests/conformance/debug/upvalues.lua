-- needs: debug
-- debug.getupvalue and setupvalue (§5.9): Lua closures by index, shared upvalues, .NET functions, errors.
local up1, up2 = 10, 20
local function u() return up1 + up2 end
print(debug.getupvalue(u, 1))
print(debug.getupvalue(u, 2))
print(select("#", debug.getupvalue(u, 3)), select("#", debug.getupvalue(u, 0)), select("#", debug.getupvalue(u, -1)))
print(debug.setupvalue(u, 1, 5), u(), up1)
print(select("#", debug.setupvalue(u, 3, 5)))
local function w() up2 = up2 + 1 return up2 end
print(debug.setupvalue(w, 1, 100), u(), w())
print(select("#", debug.getupvalue(print, 1)), select("#", debug.setupvalue(print, 1, 1)))
local function counter()
  local n = 0
  return function() n = n + 1 return n end
end
local c = counter()
c()
print(debug.getupvalue(c, 1))
print(debug.setupvalue(c, 1, 10), c())
print(debug.getinfo(c, "u").nups, debug.getinfo(u, "u").nups, debug.getinfo(print, "u").nups)
print(pcall(debug.getupvalue, 1, 1))
print(pcall(debug.getupvalue, u))
print(pcall(debug.getupvalue, u, "x"))
print(pcall(debug.setupvalue, u, 1))
print(pcall(debug.setupvalue, 1, 1, 1))
