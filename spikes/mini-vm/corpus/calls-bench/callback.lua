-- 100k calls from Lua to a .NET function (inc), which returns its argument plus one.
function bench()
  local x = 0
  for i = 1, 100000 do x = inc(x) end
  return x
end
