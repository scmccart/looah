-- Hash part with string keys: insert, lookup, delete (table spike). Keys are built once, outside the timed call.
local keys = {}
for i = 1, 2000 do keys[i] = "key" .. i end
function bench()
  local sum = 0
  for rep = 1, 20 do
    local t = {}
    for i = 1, 2000 do t[keys[i]] = i end
    for j = 1, 5 do
      for i = 1, 2000 do sum = sum + t[keys[i]] end
    end
    for i = 1, 2000, 2 do t[keys[i]] = nil end
    for i = 1, 2000 do
      local v = t[keys[i]]
      if v then sum = sum + v end
    end
  end
  return sum
end
