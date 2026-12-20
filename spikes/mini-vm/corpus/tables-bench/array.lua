-- Array part: fill then sum (table spike). Written for this spike.
function bench()
  local sum = 0
  for rep = 1, 20 do
    local t = {}
    for i = 1, 10000 do t[i] = i end
    for i = 1, 10000 do sum = sum + t[i] end
  end
  return sum
end
