-- table.sort of 100,000 numbers, of 100,000 strings, and of 20,000 records with a Lua comparator. The data comes from
-- a fixed LCG (Park-Miller, exact in doubles and in 5.4's integers), so every engine sorts the same arrays.
local seed = 12345
local function nextint()
  seed = (seed * 16807) % 2147483647
  return seed
end

local numbers, strings, records = {}, {}, {}
for i = 1, 100000 do numbers[i] = nextint() end
for i = 1, 100000 do strings[i] = "k" .. nextint() end
for i = 1, 20000 do records[i] = { score = nextint() % 1000, id = i } end

local function copy(src)
  local t = {}
  for i = 1, #src do t[i] = src[i] end
  return t
end

function bench()
  local a = copy(numbers)
  table.sort(a)
  local b = copy(strings)
  table.sort(b)
  local c = copy(records)
  table.sort(c, function(x, y) return x.score > y.score end)
  return a[1] + a[#a] + #b[1] + c[1].score + c[#c].score
end
