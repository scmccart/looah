-- needs: debug
-- debug.traceback (§5.9, db_errorfb): messages, levels, truncation, tail calls, pcall levels and argument quirks.
print(debug.traceback())
print(debug.traceback("msg"))
print(debug.traceback("msg", 1))
print(debug.traceback("msg", 2))
print(debug.traceback("msg", 0))
print(debug.traceback("msg", 100))
print(debug.traceback("msg", -1))
print(debug.traceback("msg", -3))
print(debug.traceback("msg", "2"))
print(debug.traceback(12))
print(debug.traceback(nil))
print(type(debug.traceback({})))
print(debug.traceback(nil, 1))
print(debug.traceback("x", "a"))
print(debug.traceback("x", 1, "e"))
print(pcall(debug.traceback, "x", nil))
print(pcall(debug.traceback, "x", {}))

local function f() print(debug.traceback("in f", 1)) end
f()
local function g() return f() end
g()
local function h() g() end
h()
pcall(f)
pcall(function() print(debug.traceback("in pcall")) end)
print(select(2, xpcall(function() error("boom") end, debug.traceback)))
print(select(2, xpcall(function() local x = nil; return x.y end, debug.traceback)))

local t = setmetatable({}, {__index = function(t, k) print(debug.traceback("meta")) return k end})
local _ = t.key

for _ in (function() print(debug.traceback("iterator")) return nil end) do end

local function deep(n, level)
  if n == 0 then print(debug.traceback("deep", level)) else deep(n - 1, level) end
end
for _, level in ipairs({0, 1, 2, 5, 11, 12, 13, 20, 30}) do deep(30, level) end
deep(9, 1)
deep(10, 1)
deep(11, 1)
deep(12, 0)

local function tail(n) if n == 0 then print(debug.traceback("tails")) return end return tail(n - 1) end
tail(30)
