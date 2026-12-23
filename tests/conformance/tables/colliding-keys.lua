-- Keys crafted to share one hash in looah give the results any keys do (D-082). In looah these tables change their storage
-- on the way. Order isn't printed: it isn't specified.
local A, B = "aaaaaaaaaaaaaaaa", "aaaaaaa\225aaaaeaa\225"
local strings = { "" }
for bit = 1, 10 do
  local longer = {}
  for i = 1, #strings do
    longer[2 * i - 1] = strings[i] .. A
    longer[2 * i] = strings[i] .. B
  end
  strings = longer
end

local fractions, whole, names = {}, {}, {}
for i = 1, 1000 do
  fractions[i] = 1 + i * (2 ^ 32 + 1) / 2 ^ 52
  whole[i] = 2 ^ 52 + i * (2 ^ 32 + 1)
  names[i] = "name" .. i
end

local function count(t)
  local n, sum = 0, 0
  for k, v in pairs(t) do n, sum = n + 1, sum + v end
  return n, sum
end

local function check(what, keys, t)
  for i = 1, #keys do t[keys[i]] = i end
  local right = true
  for i = 1, #keys do right = right and t[keys[i]] == i end
  print(what, "filled", right, count(t))

  for i = 1, #keys, 3 do t[keys[i]] = nil end
  for i = 1, #keys do right = right and t[keys[i]] == (i % 3 ~= 1 and i or nil) end
  print(what, "thinned", right, count(t))

  for i = 1, #keys, 3 do t[keys[i]] = -i end
  t.other, t[1], t[true] = 1, 2, 3
  print(what, "refilled", t.other, t[1], t[true], count(t))

  local seen = 0
  for k in pairs(t) do t[k] = nil seen = seen + 1 end
  print(what, "emptied", seen, next(t))
end

for _, mode in ipairs { "strong", "k", "v", "kv" } do
  local meta = mode ~= "strong" and { __mode = mode } or nil
  check(mode .. " strings", strings, setmetatable({}, meta))
  check(mode .. " fractions", fractions, setmetatable({}, meta))
  check(mode .. " whole numbers", whole, setmetatable({}, meta))
  check(mode .. " names", names, setmetatable({}, meta))
end

-- Records whose first keys collide.
local sum = 0
for i = 1, #strings do
  local r = {}
  r[strings[i]] = i
  r.x = 1
  for k, v in pairs(r) do sum = sum + v end
end
print("records", sum)

-- The same strings as constants of one chunk, and as names of globals that differ.
local source = { "local t, n = {}, 0 " }
for i = 1, #strings do source[#source + 1] = ("t[%q] = %d "):format(strings[i], i) end
source[#source + 1] = "for k, v in pairs(t) do n = n + v end return n, t[...]"
print("constants", loadstring(table.concat(source))(strings[7]))
