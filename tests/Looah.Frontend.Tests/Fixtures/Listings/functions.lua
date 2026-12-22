-- Functions, closures, upvalues, varargs, methods and calls.
function a() end
function a.b.c() end
function a.b:m(p, q) return self, p, q end
local function rec(n) if n > 0 then return rec(n - 1) end end
local function va(...) return ... end
local function va2(x, ...) local n = select('#', ...) return x, n, ... end
local function old(...) return arg end
local function old2(a, ...) return a end
local function outer()
  local u = 1
  return function()
    local v = u
    return function() return u + v end
  end
end
f(1, 2, 3)
f(...)
f(g())
f(1, g())
f"str"
f{1, 2}
f[[long]]
obj:method(1)
obj.field:method"s"
obj:method{}
local r = f()
local s = (f())
return f(1)
