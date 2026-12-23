-- Weak keys hold their values strongly, as 5.1 has no ephemerons (D-081). First, chains: each value is the next key.
-- When looah's entries were ephemerons, one collection of the first chain took minutes.
local N = 20000

local function count(t)
  local n = 0
  for _ in pairs(t) do n = n + 1 end
  return n
end

-- One table.
local hold = setmetatable({}, { __mode = "k" })
local head = {}
local k = head
for i = 1, N do local n = {} hold[k] = n k = n end
collectgarbage()
print(count(hold))

-- Every link can still be followed from the head.
local steps = 0
k = head
while hold[k] do k = hold[k] steps = steps + 1 end
print(steps)

-- A table per link, all held.
local tables, first = {}, {}
k = first
for i = 1, 5000 do
  local n = {}
  tables[i] = setmetatable({}, { __mode = "k" })
  tables[i][k] = n
  k = n
end
collectgarbage()
steps, k = 0, first
for i = 1, 5000 do k = tables[i][k] steps = steps + (k and 1 or 0) end
print(steps)

-- Each table reachable only through the link before.
local start, outer = {}, setmetatable({}, { __mode = "k" })
k = start
local h = outer
for i = 1, 5000 do
  local n, inner = {}, setmetatable({}, { __mode = "k" })
  h[k] = { n, inner }
  k, h = n, inner
end
collectgarbage()
steps, k, h = 0, start, outer
while h[k] do local link = h[k] k, h = link[1], link[2] steps = steps + 1 end
print(steps)

-- A big table of object -> data loses the entries whose object is gone and keeps the rest.
local objects, data = {}, setmetatable({}, { __mode = "k" })
for i = 1, 2000 do
  local o = {}
  if i % 2 == 0 then objects[#objects + 1] = o end
  data[o] = { i }
end
collectgarbage()
collectgarbage()
print(count(data), data[objects[1]][1], data[objects[1000]][1])

-- A value that is its own key, refers to it, or reaches it through a closure or another entry keeps the entry.
local own = setmetatable({}, { __mode = "k" })
for i = 1, 100 do
  local a, b, c, d, e = {}, {}, {}, {}, {}
  own[a] = a
  own[b] = { owner = b }
  own[c] = function() return c end
  own[d] = { e }
  own[e] = { d }
  own[{}] = {}
end
collectgarbage()
collectgarbage()
print(count(own))
for key in pairs(own) do own[key] = 1 end
collectgarbage()
collectgarbage()
print(count(own))

-- Once the head of a chain goes, a collection takes a link or so, not the chain.
local line = setmetatable({}, { __mode = "k" })
local front = {}
k = front
for i = 1, 1000 do local n = {} line[k] = n k = n end
k, front = nil
for i = 1, 5 do collectgarbage() end
local left = count(line)
print(left < 1000, left >= 990)

-- Overwriting and removing.
for i = 1, 1000 do data[objects[i]] = i % 2 == 0 and { -i } or nil end
print(count(data), data[objects[1]], data[objects[2]][1])
for i = 1, 1000 do data[objects[i]] = i end
print(count(data), data[objects[1]], data[objects[1000]])
