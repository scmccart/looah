-- needs: debug
-- debug.getinfo (§5.9): fields for each option, by level and by function, on Lua, .NET, tail-call and pcall levels.
-- Only 5.1's fields are shown, and a metamethod's level is in luajit/debug/getinfo.lua: LuaJIT adds "u"'s nparams and
-- isvararg, and names metamethods (add-luajit-extensions 1.3).
local function show(t)
  if t == nil then print("nil") return end
  local keys = {}
  for k in pairs(t) do if k ~= "nparams" and k ~= "isvararg" then keys[#keys + 1] = k end end
  table.sort(keys)
  local out = {}
  for _, k in ipairs(keys) do
    local v = t[k]
    if type(v) == "table" then
      local lines = {}
      for line in pairs(v) do lines[#lines + 1] = line end
      table.sort(lines)
      v = "{" .. table.concat(lines, ",") .. "}"
    elseif type(v) == "function" then
      v = "<function>"
    end
    out[#out + 1] = k .. "=" .. tostring(v)
  end
  print(table.concat(out, " "))
end

show(debug.getinfo(1))
show(debug.getinfo(1, "S"))
show(debug.getinfo(1, "l"))
show(debug.getinfo(1, "L"))
show(debug.getinfo(0, "nSl"))
show(debug.getinfo(2, "nSlu"))
show(debug.getinfo(3, "nSlu"))
show(debug.getinfo(1000))
print(debug.getinfo(1, "f").func ~= nil, debug.getinfo(0, "f").func == debug.getinfo)

local function f() return debug.getinfo(1, "nSlu") end
show(f())
local up = 1
local function withup() return up, debug.getinfo(1, "nSlu") end
show(select(2, withup()))
gf = function() return debug.getinfo(1, "n") end
show(gf())
local t = {m = function(self) return debug.getinfo(1, "n") end, f = function() return debug.getinfo(1, "n") end}
show(t:m())
show(t.f())
local function caller() local i = debug.getinfo(2, "nSl") return i end
local function outer() return (caller()) end
show(outer())

local function tc() return debug.getinfo(2, "nSluf") end
local function tcc() return tc() end
show(tcc())
show((function() return debug.getinfo(1, "nSl") end)())

show(debug.getinfo(-1))
show(debug.getinfo(-1, "x"))

pcall(function() show(debug.getinfo(1, "nSl")) show(debug.getinfo(2, "nSlu")) show(debug.getinfo(3, "nSl")) end)
xpcall(function() show(debug.getinfo(2, "nSl")) end, print)
for _ in function() show(debug.getinfo(1, "nSl")) end do end

show(debug.getinfo(print))
show(debug.getinfo(print, "SlunL"))
show(debug.getinfo(f, "SlunL"))
show(debug.getinfo(withup, "Su"))
local multi = function()
  local a = 1
  local b = 2
  return a + b
end
show(debug.getinfo(multi, "SL"))

local chunk = loadstring("return debug.getinfo(1, 'Sl')")
show(chunk())
show(loadstring("return debug.getinfo(1, 'S')", "=custom")())
show(loadstring("return debug.getinfo(1, 'S')", "@file.lua")())
show(loadstring("\n\nlocal function q()\nend\nreturn debug.getinfo(q, 'S')")())

print(pcall(debug.getinfo, 1, "x"))
print(pcall(debug.getinfo, print, "x"))
print(pcall(debug.getinfo, "a"))
print(pcall(debug.getinfo))
print(pcall(debug.getinfo, {}))
show(debug.getinfo("1", "S"))
show(debug.getinfo(1.9, "l"))
