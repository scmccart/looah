-- Debug information for nested scopes and shadowed names: each local's pc range, and the line of every instruction.
local x = 1
local x = x + 1
do
  local x = x * 2
  local y = x
  do
    local x, y = y, x
    print(x, y)
  end
  print(x)
end

for i = 1, 3 do
  local i = i * 2
  for i, x in pairs({}) do
    local x = x
  end
end

local function f(x, ...)
  local x = x or ...
  while x do
    local x = false
    if x then local x; break end
  end
  repeat
    local x = x
  until x
  return function(x) local x = x; return x end
end

local t = {
  x,
  x
  +
  1,
}
