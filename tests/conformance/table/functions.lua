-- table.insert, remove, maxn, getn, setn, foreach and foreachi: results, edges, raw access and argument errors.

local function show(t, n)
  local parts = {}
  for i = 1, n or #t do parts[#parts + 1] = tostring(t[i]) end
  return "{" .. table.concat(parts, ",") .. "} #" .. #t
end

local function try(f, ...)
  print(pcall(f, ...))
end

-- insert
local t = {}
table.insert(t, "a")
table.insert(t, "b")
table.insert(t, 1, "c")
table.insert(t, 2, "d")
table.insert(t, #t + 1, "e")
print(show(t))
print(select("#", table.insert(t, "f")))

t = {5, 3, 1}
table.insert(t, 10, 9)
print(show(t), t[10])
t = {5, 3, 1}
table.insert(t, 4, 7)
print(show(t))
t = {5, 3, 1}
table.insert(t, 0, 7)
print(show(t), t[0])
t = {5, 3, 1}
table.insert(t, -2, 7)
print(show(t), t[-2], t[-1], t[0])
-- Below zero, keys present move up one and gaps follow them.
t = {5, 3, [0] = "z", [-1] = "y", [-3] = "w", [-6] = "u", [-7] = "s", [-2.5] = "f", x = 1}
table.insert(t, -6, 7)
local below = {}
for i = -8, 3 do below[#below + 1] = tostring(t[i]) end
print(table.concat(below, " "), t[-2.5], t.x)
t = {5, 3, [-1] = "y"}
table.insert(t, -1, 7)
print(t[-1], t[0], t[1], t[2], t[3])
t = {1, 2}
table.insert(t, "3", "x")
print(show(t))
t = {1, 2}
table.insert(t, 1.9, "x")
print(show(t))
t = {1, 2}
table.insert(t, nil)
print(show(t))
t = {1, 2, 3}
table.insert(t, 2, nil)
print(show(t, 4))

try(table.insert)
try(table.insert, {})
try(table.insert, {}, 1, 2, 3)
try(table.insert, nil, 1)
try(table.insert, "x", 1)
try(table.insert, {}, "a", 1)
try(table.insert, {}, {}, 1)

-- remove
t = {1, 2, 3, 4, 5}
print(table.remove(t), show(t))
print(table.remove(t, 1), show(t))
print(table.remove(t, 2), show(t))
print(select("#", table.remove(t, 0)), select("#", table.remove(t, 3)), select("#", table.remove(t, -1)))
print(table.remove(t, #t), show(t))
print(table.remove(t), show(t))
print(select("#", table.remove(t)), select("#", table.remove({})))
print(select("#", table.remove({}, 1)), select("#", table.remove({}, 0)))
t = {1, 2, 3}
print(table.remove(t, "2"), show(t))
t = {1, nil, 3}
t[2] = nil
print(table.remove(t, 1), show(t, 3))
try(table.remove)
try(table.remove, 1)
try(table.remove, {1}, "x")
try(table.remove, {1}, {})

-- maxn
print(table.maxn({}), table.maxn({1, 2, 3}), table.maxn({[10] = 1, [2.5] = 1}))
print(table.maxn({[-1] = 1, x = 2}), table.maxn({1, nil, 3}), table.maxn({[1e300] = true}))
print(table.maxn({[0.5] = 1}), table.maxn({a = 1, [3] = 1, [7] = nil}))
try(table.maxn)
try(table.maxn, 1)

-- getn and setn
print(table.getn({}), table.getn({1, 2, 3}), table.getn({n = 5}), table.getn({1, 2, nil, 4}))
try(table.getn)
try(table.getn, "abc")
try(table.setn, {}, 1)
try(table.setn, {1, 2})
try(table.setn)
try(table.setn, 1, 1)

-- foreach
print(table.foreach({}, print))
print(table.foreach({10}, function(k, v) return "stop" end))
print(table.foreach({10, 20, 30}, function(k, v) print("visit", k, v) end))
print(table.foreach({10, 20, 30}, function(k, v) if v == 20 then return k, v end end))
print(table.foreach({x = false}, function(k, v) return v end))
print(select("#", table.foreach({1}, function() end)))
try(table.foreach)
try(table.foreach, {})
try(table.foreach, {}, 1)
try(table.foreach, 1, print)
try(table.foreach, {1}, function() error("inner") end)

-- foreachi
print(table.foreachi({}, print))
print(table.foreachi({"a", "b", "c"}, function(i, v) print("visit", i, v) end))
print(table.foreachi({"a", "b", "c"}, function(i, v) if v == "b" then return i * 10 end end))
print(table.foreachi({"a", "b", x = "y"}, function(i, v) print("only", i, v) end))
t = {1, 2, 3}
print(table.foreachi(t, function(i, v) t[i + 1] = nil print("shrinking", i, v) end))
t = {1, 2}
print(table.foreachi(t, function(i, v) t[#t + 1] = v print("growing", i, v) end), #t)
try(table.foreachi)
try(table.foreachi, {})
try(table.foreachi, {}, "f")
try(table.foreachi, nil, print)

-- Raw access: no __index, __newindex or __len.
local proxy = setmetatable({}, {
  __index = function(_, k) return "meta" .. tostring(k) end,
  __newindex = function() error("__newindex was used") end,
  __len = function() return 42 end,
})
print(table.getn(proxy), #proxy, table.maxn(proxy))
table.insert(proxy, "x")
table.insert(proxy, 1, "y")
print(rawget(proxy, 1), rawget(proxy, 2), table.getn(proxy))
print(table.remove(proxy), table.remove(proxy), select("#", table.remove(proxy)))
print(table.foreachi(proxy, print))
rawset(proxy, 1, "z")
print(table.foreachi(proxy, function(i, v) print("raw", i, v) end), table.maxn(proxy))
print(pcall(table.foreachi, setmetatable({}, {__index = {1, 2, 3}}), print))
print(table.getn(setmetatable({}, {__len = function() return 5 end})))
print(table.getn(setmetatable({1, 2}, {__index = function(_, k) if k == 3 then return 3 end end})))

-- Errors carry the caller's position.
print(pcall(function() table.insert({}, 1, 2, 3) end))
print(pcall(function() table.setn({}) end))
print(pcall(function() table.insert() end))
