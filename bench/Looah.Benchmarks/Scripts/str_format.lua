-- string.format of numbers: integers, fixed and general floating point, hex and a string.
function bench()
  local total = 0
  for i = 1, 10000 do
    local s = string.format("%d %5.2f %x %s %g", i, i / 7, i, "id", i * 1.5)
    total = total + #s
  end
  return total
end
