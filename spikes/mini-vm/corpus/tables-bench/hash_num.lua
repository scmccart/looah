-- Hash part with scattered number keys: insert, lookup, delete (table spike).
function bench()
  local sum = 0
  for rep = 1, 20 do
    local t = {}
    for i = 1, 2000 do t[(i * 7919) % 100003] = i end
    for j = 1, 5 do
      for i = 1, 2000 do sum = sum + t[(i * 7919) % 100003] end
    end
    for i = 1, 2000, 2 do t[(i * 7919) % 100003] = nil end
    for i = 1, 2000 do
      local v = t[(i * 7919) % 100003]
      if v then sum = sum + v end
    end
  end
  return sum
end
