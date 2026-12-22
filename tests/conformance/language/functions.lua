local function add(a, b) return a + b end
print(add(1, 2), add(10, -4))
local function multi() return 1, 2, 3 end
local a, b, c, d = multi()
print(a, b, c, d)
local function fact(n) if n <= 1 then return 1 end return n * fact(n - 1) end
print(fact(10))
function globalFn(x) return x * 2 end
print(globalFn(21))
local lib = {}
function lib.square(x) return x * x end
lib.cube = function(x) return x * x * x end
print(lib.square(5), lib.cube(3))
local function noret() end
print(noret() == nil)
local function apply(f, x) return f(x) end
print(apply(function(v) return v + 100 end, 1))
print(type(add), type(nil), type("s"), type(1), type({}), type(true))
print(tostring(12), tostring(nil), tonumber(" 42 "), tonumber("z"))
