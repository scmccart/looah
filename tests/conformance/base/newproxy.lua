-- newproxy and gcinfo, which 5.1 has but its manual doesn't mention.
local function try(...) print(pcall(...)) end

-- Without a metatable.
print(type(newproxy()), select("#", newproxy()))
print(getmetatable(newproxy()), getmetatable(newproxy(nil)), getmetatable(newproxy(false)))
print(newproxy() == newproxy())
print(getmetatable(newproxy(false, true)))

-- With a new one, empty.
local p = newproxy(true)
local mt = getmetatable(p)
print(type(p), type(mt), next(mt), getmetatable(mt))
print(getmetatable(newproxy(true)) == mt)

-- Sharing a proxy's.
local q = newproxy(p)
print(q ~= p, getmetatable(q) == mt, getmetatable(newproxy(q)) == mt)

-- Only a metatable newproxy(true) made, whatever has it.
try(newproxy, newproxy())
try(newproxy, 1)
try(newproxy, "x")
try(newproxy, {})
try(newproxy, print)
try(newproxy, setmetatable({}, {}))
try(function() newproxy(io and io.stdout or 1) end)
print(getmetatable(newproxy(setmetatable({}, mt))) == mt)

-- What proxies are for: metamethods a table can't have.
mt.__len = function() return 42 end
mt.__index = function(_, k) return k .. "?" end
mt.__call = function(_, ...) return select("#", ...) end
mt.__eq = function() return true end
mt.__tostring = function() return "a proxy" end
print(#p, p.x, p(1, 2, 3), p == q, p == newproxy(true), tostring(q))
try(function() p.x = 1 end)
mt.__metatable = "locked"
print(getmetatable(p), getmetatable(newproxy(p)))

-- As weak keys and values.
local weak = setmetatable({}, { __mode = "k" })
weak[p] = "kept"
for i = 1, 100 do weak[newproxy(p)] = i end
collectgarbage()
local n = 0
for k, v in pairs(weak) do n = n + 1 print(k == p, v) end
print(n)

-- gcinfo: the count in KB, whole; arguments are ignored.
print(type(gcinfo()), gcinfo() % 1, select("#", gcinfo(1, "x")))
print(gcinfo() <= collectgarbage("count") + 1000)
