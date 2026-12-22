-- table.move(a1, f, e, t [, a2]) (add-luajit-extensions 3.5, design D4), as LuaJIT 2.1 runs it: raw reads and writes,
-- a backward copy when the ranges overlap upwards in one table, positions kept as numbers and each key truncated when
-- it is used.
local function dump(t)
  local keys = {}
  for k in pairs(t) do keys[#keys + 1] = k end
  table.sort(keys, function(a, b) if type(a) ~= type(b) then return type(a) < type(b) end return a < b end)
  local out = {}
  for _, k in ipairs(keys) do out[#out + 1] = k .. "=" .. tostring(t[k]) end
  return "{" .. table.concat(out, " ") .. "}"
end

local function show(a1, f, e, t, a2)
  local r = table.move(a1, f, e, t, a2)
  print(f, e, t, r == (a2 or a1), dump(r))
end

-- Overlap in both directions, and the same table as a2.
show({ 1, 2, 3 }, 1, 3, 2)
show({ 1, 2, 3, 4, 5 }, 2, 5, 1)
show({ 1, 2, 3, 4, 5 }, 1, 4, 2)
show({ 1, 2, 3, 4, 5 }, 1, 3, 3)
show({ 1, 2, 3, 4, 5 }, 1, 5, 1)
local same = { 1, 2, 3 }
show(same, 1, 3, 3, same)

-- Into another table; an empty range; a range past the source; negative and zero positions.
show({ 1, 2, 3 }, 1, 3, 1, {})
show({ 1, 2, 3 }, 2, 3, 5, { "a", "b" })
show({ 1, 2, 3 }, 3, 1, 1, {})
show({ 1, 2, 3 }, 2, 6, 1, {})
show({ [-1] = "m", [0] = "z", 1 }, -1, 1, 10, {})
show({ 1, 2, 3 }, 1, 3, -1, {})
show({ a = 1, b = 2, 1, 2 }, 1, 2, 3)

-- Positions that aren't integers, and numeric strings.
local src = {}
for i = -4, 4 do src[i] = i end
for _, p in ipairs { { 0.5, 0.5, 1 }, { -0.5, -0.5, 1 }, { 0.9, 0.9, 1 }, { -0.9, -0.9, 1 }, { 1, 1, 1.9 },
  { 1, 1, -0.1 }, { 1.5, 2.5, 3 }, { -1.5, 2.5, 1 }, { "2", "3", "1" }, { " 0x2 ", 2, 1 } } do
  show(src, p[1], p[2], p[3], {})
end

-- Positions out of the 32-bit range, and NaN, which copies nothing.
show(src, 2^31 + 1, 2^31 + 1, 1, {})
show(src, 1, 1, 2^32 + 1, {})
show(src, 0/0, 1, 1, {})
show(src, 1, 0/0, 1, {})

-- Metamethods are not called.
local log = {}
local mt = {
  __index = function(_, k) log[#log + 1] = "index " .. k return k * 10 end,
  __newindex = function(_, k, v) log[#log + 1] = "newindex " .. k end,
}
local p = setmetatable({}, mt)
print(dump(table.move(p, 1, 3, 1, {})), #log)
local q = setmetatable({}, mt)
table.move({ 7, 8 }, 1, 2, 1, q)
print(rawget(q, 1), rawget(q, 2), #log)

-- Errors, with LuaJIT's argument numbers.
local function try(f)
  local ok, e = pcall(f)
  print(ok, (string.gsub(e, "^[^:]*:%d+: ", ""))) -- LuaJIT's position before the message isn't a listed extension
end
try(function() return (table.move(1, 1, 2, 3)) end)
try(function() return (table.move({}, nil, 2, 3)) end)
try(function() return (table.move({}, 1, "x", 3)) end)
try(function() return (table.move({}, 1, 2)) end)
try(function() return (table.move({}, 1, 2, 3, 5)) end)
try(function() return (table.move({}, 1, 2, 3, false)) end)
try(function() return (table.move()) end)
print(select("#", table.move({}, 1, 2, 3)), select("#", table.move({}, 1, 2, 3, nil)))
