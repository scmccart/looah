-- __gc of userdata (2.10.1), with collections asked for, so that when handlers run doesn't depend on the collector.
local log = {}
local function flush() print(#log, table.concat(log, " ")) log = {} end

local function proxy(gc)
  local p = newproxy(true)
  getmetatable(p).__gc = gc
  return p
end

-- Once, with the userdata, and not while something holds it.
local kept = proxy(function(p) log[#log + 1] = type(p) .. tostring(getmetatable(p) ~= nil) end)
collectgarbage()
flush()
kept = nil
collectgarbage()
flush()
collectgarbage()
flush()

-- The newest first.
do local held = {}   -- until all are made, or .NET might find the first ones by itself
  for i = 1, 5 do held[i] = proxy(function() log[#log + 1] = i end) end
end
collectgarbage()
flush()

-- Proxies that share a metatable, whose handler came later than they did.
do
  local first = newproxy(true)
  local others = {}
  for i = 1, 3 do others[i] = newproxy(first) end
  getmetatable(first).__gc = function() log[#log + 1] = "shared" end
end
collectgarbage()
flush()

-- The handler is the one there when it is to run, and nothing is fine too.
do
  local p = proxy(function() log[#log + 1] = "old" end)
  getmetatable(p).__gc = function() log[#log + 1] = "new" end
  local q = proxy(function() log[#log + 1] = "never" end)
  getmetatable(q).__gc = nil
end
collectgarbage()
flush()

-- One that is stored works as before, and isn't finalized again.
do
  local p = proxy(function(p) back = p log[#log + 1] = "stored" end)
  getmetatable(p).__index = function(_, k) return k .. "?" end
end
collectgarbage()
flush()
print(back.x, type(getmetatable(back).__gc))
back = nil
collectgarbage()
collectgarbage()
flush()

-- Errors come out of collectgarbage. The others run later.
do local held = {}
  for i = 1, 3 do held[i] = proxy(function() log[#log + 1] = i if i == 2 then error("oops", 0) end end) end
end
print(pcall(collectgarbage))
flush()
print(pcall(collectgarbage))
flush()
do proxy(function() error({ code = 7 }) end) end
print(select(2, pcall(collectgarbage)).code)
do proxy(function() local x = nil; return x.y end) end
print(pcall(collectgarbage, "collect"))
do proxy(5) end
print(pcall(collectgarbage))

-- In a coroutine, where a handler can't yield.
do proxy(function() log[#log + 1] = tostring(pcall(coroutine.yield, 1)) end) end
print(coroutine.wrap(function() collectgarbage() return "returned" end)())
flush()
do proxy(function() error("in a coroutine", 0) end) end
print(coroutine.resume(coroutine.create(function() collectgarbage() end)))

-- Handlers that collect, and that make more.
do proxy(function() collectgarbage() log[#log + 1] = "nested" end) end
collectgarbage()
flush()
local left = 3
local function again(p)
  log[#log + 1] = left
  left = left - 1
  if left > 0 then newproxy(p) end
end
do proxy(again) end
for i = 1, 4 do collectgarbage() end
flush()

-- Weak tables: a value goes before the handler runs, a key after (2.10.2).
local keys, values = setmetatable({}, { __mode = "k" }), setmetatable({}, { __mode = "v" })
do
  local p = proxy(function(p) log[#log + 1] = tostring(keys[p]) .. " " .. tostring(values[1]) end)
  keys[p] = "key"
  values[1] = p
end
collectgarbage()
flush()
collectgarbage()
print(next(keys), next(values))

-- A weak table that only the proxy leads to.
do
  local p = newproxy(true)
  local weak = setmetatable({}, { __mode = "k" })
  weak[p] = "me"
  weak.name = "still there"
  getmetatable(p).weak = weak
  getmetatable(p).__gc = function(p)
    local weak = getmetatable(p).weak
    weak.more = 1
    local n = 0
    for _ in pairs(weak) do n = n + 1 end
    log[#log + 1] = weak[p] .. ", " .. weak.name .. ", " .. n
  end
end
collectgarbage()
flush()
