-- Global variable reads and writes (table spike).
counter = 0
function bench()
  for i = 1, 200000 do
    counter = counter + 1
    limit = i
  end
  local s = counter + limit
  counter = 0
  return s
end
