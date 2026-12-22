-- needs: debug
-- goto's closing JMP with a count and line hook set, so the interpreter's hooked loop runs it too
-- (add-luajit-extensions D2). The hook only counts; the counts aren't printed, since LuaJIT's hooks differ.
local events = 0
debug.sethook(function() events = events + 1 end, "l", 1)

local fns = {}
for i = 1, 4 do
  local x = i * 10
  fns[#fns + 1] = function() return x end
  if i % 2 == 0 then goto continue end
  x = x + 1
  ::continue::
end

local i = 1
::top::
local y = i
fns[#fns + 1] = function() return y end
i = i + 1
if i <= 3 then goto top end

do
  local f
  do
    local v = "first"
    f = function() return v end
    goto out
  end
  ::out::
  local w = "second"
  fns[#fns + 1] = function() return f() .. " " .. w end
end

debug.sethook()
local t = {}
for k = 1, #fns do t[k] = tostring(fns[k]()) end
print(table.concat(t, " "), events > 0)
