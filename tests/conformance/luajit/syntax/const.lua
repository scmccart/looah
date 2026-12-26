-- const (add-luajit-3-syntax D7).
const a = 1
const b, c = 2
const d, e, f = (function() return 3, 4, 5 end)()
print(a, b, c, d, e, f)
const function fact(n) return n <= 1 ? 1 : n * fact(n - 1) end
print(fact(5))

-- Only the variable is constant.
const t = { 1 }
t[1] = 2 t.x = 3 t.x += 1 t[#t + 1] = 5
function t.f() return "f" end
function t:g() return self.x end
print(t[1], t.x, t[2], t.f(), t:g())
t?.x = 6 print(t.x)

-- It can be captured, also by a loop's closures.
const fs = {}
for i = 1, 3 do
  const x = i * 2
  fs[i] = function() return x + a end
end
print(fs[1](), fs[2](), fs[3]())

-- Out of scope the name is free again, and an outer variable may be hidden by a constant.
do const g = 1 print(g) end
local g = 2 g = 3 print(g)
local h = 1
do const h = 2 print(h) end
h = 4 print(h)
const i = 1
const j = i + 1 print(j)
const k = (function() local k = 7 return k end)()
print(k)

-- The word is still a name wherever a 5.1 name can be.
do
  local const = 1
  const = const + 1 print(const)
  const = { v = 1 } const.v = 2 const["w"] = 3 print(const.v, const.w)
  function const(v) return v end
  print(const(4), const"5", #const{ 6 })
  const(7)
  local const z = 8   -- two statements in 5.1, and here
end
print(a)

local function rejected(source)
  print((source:gsub("\n", " ")), select(2, loadstring(source, "=c")) or "compiles")
end
rejected "const x = 1 x = 2"
rejected "const x = 1 x += 2"
rejected "const x = 1 local y y, x = 1, 2"
rejected "const x = 1 local y x, y = 1, 2"
rejected "const x = 1 function x() end"
rejected "const x = 1 function x.y() end"
rejected "const x = 1 return function() x = 2 end"
rejected "const x = 1 return function() return function() x += 2 end end"
rejected "const x = 1 do local y = x x = 3 end"
rejected "const function f() f = 1 end"
rejected "const function f() end f = 1"
rejected "const function f() local f end"
rejected "const x = 1 local x = 2"
rejected "const x = 1 local y, x = 2"
rejected "const x = 1 const x = 2"
rejected "const x, x = 1, 2"
rejected "const x, y, z, x = 1, 2"
rejected "const x = 1 local function x() end"
rejected "const x = 1 const function x() end"
rejected "const x = 1 for x = 1, 2 do end"
rejected "const x = 1 for x in y do end"
rejected "const x = 1 for y, x in y do end"
rejected "const x = 1 return function(x) end"
rejected "const x = 1 return function() local x end"
rejected "const x = 1 return x -> x"
rejected "const x = 1 return |y, x| -> x"
rejected "const self = 1 function t:f() end"
rejected "const self = 1 function t.f() end"
rejected "const x = function() local x end"
rejected "const x = x local y = x"
rejected "do const x = 1 end local x = 2 x = 3"
rejected "local x const x = 1"
rejected "local x const x = 1 x = 2"
rejected "for i = 1, 2 do const i = 1 end"
rejected "for i = 1, 2 do const i = 1 i = 2 end"
rejected "const x = 1 return function(...) local y = ... end"
rejected "const x = 1 (x) = 2"
rejected "const x\nx\n= 1"
rejected "const x\nlocal\nx\n= 1"
rejected "const 1 = 2"
rejected "const"
rejected "const = 1"
rejected "const, x = 1, 2"
rejected "const.x = 1"
rejected "const x"
rejected "const x <const> = 1"
rejected "goto l const x = 1 ::l:: y = 1"
