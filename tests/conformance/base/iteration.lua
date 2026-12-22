-- next, pairs, ipairs, select, unpack, and their argument errors.
local function try(...) print(pcall(...)) end

local t = { 10, 20, 30, nil, 50 }
for i, v in ipairs(t) do print("ipairs", i, v) end
for i, v in ipairs({}) do print("never") end
print(select('#', ipairs({})), ipairs({}) == ipairs({ 1 }))
try(ipairs)
try(ipairs, "s")
local proxy = setmetatable({}, { __index = function(_, k) return k < 3 and k * 2 or nil end })
for i, v in ipairs(proxy) do print("raw only", i, v) end

local count, sum = 0, 0
for k, v in pairs({ a = 1, b = 2, c = 3, 4, 5 }) do count = count + 1; sum = sum + v end
print("pairs", count, sum)
print(pairs({}) == next, select(3, pairs({})))
try(pairs)
try(pairs, 1)

print(next({}), next({ 7 }), next({ 7 }, 1))
print(select('#', next({})))
try(next)
try(next, {}, "missing")
local k = next({ x = 1 })
print(k)

print(select('#'), select('#', nil, nil), select(2, "a", "b", "c"), select(-1, "a", "b", "c"))
print(select(-3, "a", "b", "c"))
print(select(5, "a", "b"))
print(select("2", "a", "b"))
try(select, 0, "a")
try(select, -4, "a", "b", "c")
try(select)
try(select, "x")
try(select, {})

print(unpack({ 1, 2, 3 }))
print(unpack({ 1, 2, 3 }, 2))
print(unpack({ 1, 2, 3 }, 2, 5))
print(unpack({ 1, 2, 3 }, 3, 1))
print(select('#', unpack({}, 1, 3)), select('#', unpack({})))
print(unpack({ 1, 2, 3 }, -1, 1))
print(unpack({ n = 1, [1] = "a", [2] = "b" }))
try(unpack)
try(unpack, "s")
try(unpack, {}, 1, 1e8)
try(unpack, {}, "a")
