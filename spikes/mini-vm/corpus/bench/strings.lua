-- String building: concatenation and number formatting (allocates by nature).
function bench()
  local count = 0
  for i = 1, 2000 do
    local s = ""
    for j = 1, 20 do s = s .. j .. "," end
    count = count + #s
  end
  local parts = {}
  for i = 1, 5000 do parts[i] = "item" .. i end
  for i = 1, 5000 do count = count + #parts[i] end
  return count
end
