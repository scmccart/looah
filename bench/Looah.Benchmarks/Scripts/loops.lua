-- Tight numeric loops: dispatch, arithmetic and for-loop overhead.
function bench()
  local sum = 0
  for i = 1, 1000 do
    for j = 1, 1000 do
      local x = i * j
      if x % 3 == 0 then sum = sum + x / 3 else sum = sum - 1 end
    end
  end
  local k = 0
  while k < 500000 do k = k + 1 end
  return sum + k
end
