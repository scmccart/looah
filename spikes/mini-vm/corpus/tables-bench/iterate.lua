-- pairs and ipairs over an array and a string-keyed map (table spike).
local arr, map = {}, {}
for i = 1, 5000 do
  arr[i] = i
  map["k" .. i] = i
end
function bench()
  local s = 0
  for rep = 1, 10 do
    for i, v in ipairs(arr) do s = s + v end
    for k, v in pairs(map) do s = s + v end
    for k, v in pairs(arr) do s = s + k end
  end
  return s
end
