-- getmetatable, setmetatable and protected metatables.
local function try(...) print(pcall(...)) end

local mt = {}
local t = setmetatable({}, mt)
print(getmetatable(t) == mt, getmetatable({}), getmetatable(1), getmetatable(nil), getmetatable(print))
print(setmetatable(t, nil) == t, getmetatable(t))
try(getmetatable)
try(setmetatable, 1, {})
try(setmetatable, {}, 1)
try(setmetatable, {})
try(setmetatable)

local protected = setmetatable({}, { __metatable = "locked" })
print(getmetatable(protected))
try(setmetatable, protected, {})
try(setmetatable, protected, nil)
local falsy = setmetatable({}, { __metatable = false })
print(getmetatable(falsy))
try(setmetatable, falsy, {})

local counted = setmetatable({}, { __index = function(_, k) return k .. "!" end })
print(counted.hello, rawget(counted, "hello"))
