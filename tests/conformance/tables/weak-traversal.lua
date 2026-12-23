-- A traversal goes on from a key that is alive when the entry's value has been collected (manual 5.1, next: existing
-- fields may be cleared during a traversal). The order of the keys isn't shown.
local function values(mode, keys)
  local t = setmetatable({}, { __mode = mode })
  local held = {}
  for i = 1, #keys do t[keys[i]] = {} end
  t[held] = "a string, which a weak key holds"
  t.last = held
  return t, held
end

local function walk(mode, keys)
  local t, held = values(mode, keys)
  local steps, sawHeld, sawLast = 0, false, false
  local ok, message = pcall(function()
    local k = next(t)
    while k ~= nil do
      steps = steps + 1
      sawHeld = sawHeld or k == held
      sawLast = sawLast or k == "last"
      collectgarbage()
      k = next(t, k)
    end
  end)
  print(mode, ok, message, steps >= 2 and steps <= #keys + 2, sawHeld, sawLast)
end

local strings, objects, numbers = {}, {}, {}
for i = 1, 20 do strings[i], objects[i], numbers[i] = "k" .. i, {}, i + 0.5 end
for _, mode in ipairs { "v", "kv" } do
  walk(mode, strings)
  walk(mode, objects)
  walk(mode, numbers)
end

-- The same with pairs, whose body drops the values of a table it holds.
local owner = {}
local t = setmetatable({}, { __mode = "kv" })
for i = 1, 20 do local v = {} owner[i] = v t["k" .. i] = v end
t[owner] = "string"
local n = 0
print(pcall(function()
  for k, v in pairs(t) do
    n = n + 1
    v = nil
    for i = 1, 20 do owner[i] = nil end
    collectgarbage()
  end
end))
print(n >= 1 and n <= 21)

-- A key whose value was collected takes a new one.
local key = {}
t = setmetatable({}, { __mode = "kv" })
t[key], t.name = {}, {}
collectgarbage()
print(t[key], t.name)
t[key], t.name = key, key
collectgarbage()
print(t[key] == key, t.name == key)
