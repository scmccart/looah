-- Control flow, loops, breaks and blocks.
local x = 0
if x then x = 1 elseif x == 2 then x = 3 elseif x then x = 4 else x = 5 end
if x then end
if x then else end
while x < 10 do x = x + 1 end
while true do if x then break end end
while x do
  local y = x
  if y then break end
  f = function() return y end
end
repeat x = x - 1 until x < 0
repeat local z = x; g = function() return z end until z
repeat local w = 1 until w
for i = 1, 10 do x = x + i end
for i = 10, 1, -1 do x = x - i end
for i = 1, x do local j = i; h = function() return i + j end end
for k, v in pairs(t) do x = k end
for k in next, t do break end
for a, b, c, d in f() do x = a end
do local q = 1; local function r() return q end end
do end
for i = 1, 3 do
  for j = 1, 3 do
    if j == 2 then break end
  end
  if i == 2 then break end
end
while x do
  do
    local cap = 1
    m = function() return cap end
    if cap then break end
  end
end
