-- table.new and table.clear (add-luajit-extensions 3.2, design D4, open question 3): reached through require, which
-- also sets the field in the table library's table.
print("before", table.new, table.clear, package.loaded["table.new"], package.loaded["table.clear"])
print(type(package.preload["table.new"]), type(package.preload["table.clear"]))
local new = require "table.new"
print("new", type(new), table.new == new, package.loaded["table.new"] == new, table.clear)
local clear = require "table.clear"
print("clear", type(clear), table.clear == clear, require "table.new" == new, require "table.clear" == clear)

-- A presized table is empty, and fills as any other.
local t = new(100, 10)
print(next(t), #t)
for i = 1, 100 do t[i] = i end
t.x, t.y = "x", "y"
print(#t, t[100], t.x)
for _, sizes in ipairs { { 0, 0 }, { 1, 0 }, { 0, 1 }, { -1, 0 }, { "3", "4" }, { 1.5, 2.7 }, { 2^27, 0 }, { 0, 2^26 } } do
  local ok, r = pcall(new, sizes[1], sizes[2])
  print(sizes[1], sizes[2], ok, type(r), ok and next(r))
end

-- table.new's limits.
local function try(f, ...)
  local ok, e = pcall(f, ...)
  print(ok, (string.gsub(tostring(e), "^[^:]*:%d+: ", ""))) -- LuaJIT's position before the message isn't a listed extension
end
try(new, 2^27 + 1, 0)
try(new, 0, 2^26 + 1)
try(new, -2, 0)
try(new, 0, -1)
try(new, 2^31, 0)
try(new)
try(new, 1)
try(new, "x", 1)

-- Clearing removes every key, array and hash, keeps the metatable and the table's identity, and returns nothing.
local mt = { __index = function(_, k) return "default " .. tostring(k) end }
local u = setmetatable({ 1, 2, 3, a = 1, b = 2, [{}] = true, [1.5] = 0 }, mt)
for i = 4, 1000 do u[i] = i end
local alias = u
print(select("#", clear(u)), next(u), #u, rawget(u, 1), u.a, getmetatable(u) == mt, alias == u)
u[1], u.z = "one", "zed"
local keys = {}
for k, v in pairs(u) do keys[#keys + 1] = tostring(k) .. "=" .. v end
table.sort(keys)
print(#u, table.concat(keys, " "))
clear(u)
clear(u)
print(next(u))

-- A table used as a metatable: after clearing it no longer supplies __index.
local meta = { __index = { greeting = "hi" } }
local obj = setmetatable({}, meta)
print(obj.greeting)
clear(meta)
print(obj.greeting)
meta.__index = function() return "again" end
print(obj.greeting)

-- A weak table.
local weak = setmetatable({}, { __mode = "k" })
local key = {}
weak[key], weak[1], weak.s = 1, 2, 3
clear(weak)
print(next(weak), weak[key])
weak[key] = "back"
print(weak[key])

try(clear)
try(clear, 1)
try(clear, nil)
