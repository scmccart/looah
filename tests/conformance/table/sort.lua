-- table.sort: orders, ties, the comparator's calls, __lt, and the errors. Pseudo-random data comes from a
-- Park-Miller generator, exact in doubles, so this needs no math library.

local seed = 42
local function rand(n)
  seed = (seed * 16807) % 2147483647
  return seed % n
end

local function show(t)
  local parts = {}
  for i = 1, #t do parts[i] = tostring(t[i]) end
  return table.concat(parts, " ")
end

-- Small arrays, every size up to a few partitions.
for n = 0, 12 do
  local t = {}
  for i = 1, n do t[i] = rand(10) end
  table.sort(t)
  print(n, show(t))
end

print(show((function() local t = {5, 2, 8, 1, 9, 3} table.sort(t, nil) return t end)()))
print(show((function() local t = {5, 2, 8, 1, 9, 3} table.sort(t, function(a, b) return a > b end) return t end)()))
print(show((function() local t = {"b", "a", "C", "", "ab", "a\255", "B", "a\1"} table.sort(t) return t end)()))
print(show((function() local t = {3.5, -1, 1e100, -1 / 0, 1 / 0, 0, 2 ^ 53} table.sort(t) return t end)()))
print(select("#", table.sort({3, 2, 1})))

-- The comparator's calls, in order, for arrays small and large enough to recurse.
local function trace(t)
  local calls = {}
  table.sort(t, function(a, b)
    calls[#calls + 1] = a .. "<" .. b
    return a < b
  end)
  print(#calls, table.concat(calls, " "))
  print(show(t))
end

trace({1})
trace({2, 1})
trace({1, 2})
trace({3, 1, 2})
trace({1, 1, 1})
trace({5, 4, 3, 2, 1})
trace({1, 2, 3, 4, 5, 6, 7, 8})
trace({4, 8, 1, 7, 3, 3, 9, 2, 6, 5, 0, 4})
do
  local t = {}
  for i = 1, 40 do t[i] = rand(20) end
  trace(t)
end

-- Ties: 1,000 records sorted by a field with ten distinct values. The sort isn't stable, so the order of equal
-- records is the algorithm's.
local records = {}
for i = 1, 1000 do records[i] = {key = rand(10), id = i} end
table.sort(records, function(a, b) return a.key < b.key end)
local lines = {}
for i = 1, 1000 do lines[#lines + 1] = records[i].key .. ":" .. records[i].id end
for i = 1, 1000, 50 do print(table.concat(lines, " ", i, i + 49)) end

-- Descending, with ties, counting calls.
local calls = 0
local scores = {}
for i = 1, 300 do scores[i] = {score = rand(7), name = "p" .. i} end
table.sort(scores, function(a, b) calls = calls + 1 return a.score > b.score end)
local names = {}
for i = 1, 300 do names[i] = scores[i].name end
print(calls, table.concat(names, " ", 1, 60))
print(table.concat(names, " ", 241, 300))

-- Larger arrays, without a comparator, and many equal elements.
do
  local t = {}
  for i = 1, 5000 do t[i] = rand(100000) end
  table.sort(t)
  local ok = true
  for i = 2, #t do ok = ok and t[i - 1] <= t[i] end
  print(#t, ok, t[1], t[2500], t[5000])
  local s = {}
  for i = 1, 2000 do s[i] = "k" .. rand(500) end
  table.sort(s)
  print(#s, s[1], s[1000], s[2000])
  local same = {}
  for i = 1, 1000 do same[i] = 7 end
  calls = 0
  table.sort(same, function(a, b) calls = calls + 1 return a < b end)
  print(calls)
  local sorted, reversed = {}, {}
  for i = 1, 1000 do sorted[i] = i reversed[i] = 1001 - i end
  calls = 0
  table.sort(sorted, function(a, b) calls = calls + 1 return a < b end)
  local first = calls
  calls = 0
  table.sort(reversed, function(a, b) calls = calls + 1 return a < b end)
  print(first, calls, reversed[1], reversed[1000])
end

-- __lt on tables.
local mt = {__lt = function(a, b) return a.v < b.v end}
local objects = {}
for i = 1, 20 do objects[i] = setmetatable({v = rand(50), id = i}, mt) end
table.sort(objects)
local text = {}
for i = 1, 20 do text[i] = objects[i].v .. "/" .. objects[i].id end
print(table.concat(text, " "))

-- Raw access: __index and __len aren't consulted.
local proxy = setmetatable({}, {__index = function() return 1 end, __len = function() return 5 end})
table.sort(proxy)
print(rawget(proxy, 1), #proxy)
local partial = setmetatable({3, 1, 2}, {__index = function(_, k) return 0 end})
table.sort(partial)
print(show(partial))

-- The comparator may return any value; only nil and false are false.
do
  local t = {3, 1, 2}
  table.sort(t, function(a, b) if a < b then return 0 end end)
  print(show(t))
end

-- Errors.
print(pcall(table.sort, {1, 2, 3, 4, 5}, function(a, b) return true end))
print(pcall(table.sort, {5, 4, 3, 2, 1}, function(a, b) return true end))
print(pcall(table.sort, {1, 2, 3}, function(a, b) return true end))
print(pcall(table.sort, {1, 2}, function(a, b) return true end))
print(pcall(table.sort, {1, "x"}))
print(pcall(table.sort, {"x", 1}))
print(pcall(table.sort, {1, 2, {}}))
print(pcall(table.sort, {{}, {}}))
print(pcall(table.sort, {true, false}))
print(pcall(table.sort, {1, 2, nil, 4}))
print(pcall(table.sort, {print, print}))
print(pcall(table.sort, {setmetatable({}, mt), 1}))
print(pcall(table.sort, {3, 1, 2}, function(a, b) error("boom") end))
print(pcall(table.sort, {3, 1, 2}, function(a, b) error("boom", 0) end))
print(pcall(table.sort, {3, 1, 2}, function(a, b) return a.x < b end))
print(pcall(table.sort))
print(pcall(table.sort, 1))
print(pcall(table.sort, {}, 1))
print(pcall(table.sort, {1, 2}, "f"))
print(pcall(table.sort, {}, {}))
print(pcall(function() table.sort({1, 2, 3, 4, 5}, function(a, b) return true end) end))
print(pcall(function() table.sort({}, true) end))

-- A comparator that errors part-way leaves the same elements.
do
  local t = {}
  for i = 1, 100 do t[i] = i * 3 % 101 end
  local n = 0
  print(pcall(table.sort, t, function(a, b)
    n = n + 1
    if n == 150 then error("stop") end
    return a < b
  end))
  local copy = {}
  for i = 1, 100 do copy[i] = t[i] end
  table.sort(copy)
  local same = true
  for i = 1, 100 do same = same and copy[i] == i end
  print(#t, same, show({t[1], t[2], t[3], t[50], t[100]}))
end
