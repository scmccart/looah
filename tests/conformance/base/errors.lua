-- error, pcall, xpcall: levels, handlers, non-string errors.
local function try(...) print(pcall(...)) end

local function level1() error("one") end
local function level2() error("two", 2) end
local function caller() level2() end
local function level0() error("zero", 0) end
try(level1)
try(caller)
try(level0)
try(error)
try(error, nil)
try(error, 42)
try(error, 42, 2)
try(error, true)
print(select('#', pcall(error)))
local e = {}
print(select(2, pcall(error, e)) == e)
try(error, "msg", 3)
try(error, "msg", "x")
local function deep() error("deep", 3) end
local function mid() deep() end
local function top() mid() end
try(top)

print(pcall(function(...) return ... end, 1, nil, 3))
print(pcall(pcall, error, "nested"))
print(pcall(nil))
try(pcall)
print(pcall(pcall))
print(select('#', pcall(function() end)))

print(xpcall(function() return 1, 2 end, print))
print(xpcall(function() error("x") end, function(m) return "handled: " .. m end))
print(xpcall(function() error({ code = 7 }) end, function(m) return type(m) == "table" and m.code end))
print(xpcall(function() error("x") end, function(m) return 1, 2, 3 end))
print(xpcall(level1, function(m) error("again") end))
try(xpcall)
try(xpcall, level1)
print(xpcall(nil, function(m) return "called nil: " .. m end))

local ok, msg = pcall(function() local x = nil; return x.y end)
print(ok, msg)
ok, msg = pcall(function() return 1 + {} end)
print(ok, msg)
ok, msg = pcall(function() return #nil end)
print(ok, msg)
ok, msg = pcall(function() undefined_global() end)
print(ok, msg)
