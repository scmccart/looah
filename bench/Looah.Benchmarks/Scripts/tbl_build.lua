-- table.insert, table.remove and table.concat: building and joining lists, as UI and log code does.
function bench()
  local total = 0
  for round = 1, 20 do
    local parts = {}
    for i = 1, 2000 do
      table.insert(parts, i)
      table.insert(parts, ",")
    end
    table.insert(parts, 1, "[")
    local s = table.concat(parts)
    total = total + #s + #table.concat(parts, " ", 1, 100)
    while #parts > 1000 do
      table.remove(parts)
    end
    table.remove(parts, 1)
    total = total + #parts
  end
  return total
end
