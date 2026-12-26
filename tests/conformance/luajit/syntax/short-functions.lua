-- needs: debug
-- Short functions (add-luajit-3-syntax D8).
local double = x -> x * 2
local add = |a, b| -> a + b
local nothing = || -> 7
local none = | | -> 8
local all = |...| -> ...
local rest = |a, ...| -> select("#", ...)
print(double(4), add(1, 2), nothing(), none(), all(1, nil, 3), rest(1, 2, 3))

-- A block as body.
local sum = |...| -> do
  local s = 0
  for _, v in ipairs { ... } do s += v end
  return s, "sum"
end
print(sum(1, 2, 3))
print((|| -> do end)(), select("#", (|| -> do end)()), (x -> do return x end)(5))

-- A body is one expression, with all of its results, and ends at a comma.
local function three() return 1, 2, 3 end
print((|| -> three())())
print((|| -> (three()))())
print(type(x -> x), 5 == 5)
local t = { x -> x + 1, y = |a| -> a + 2, [3] = || -> three(), z -> z; || -> 1, 2 }
print(t[1](1), t.y(1), type(t[3]), t[2](4), #t, t[4])
local f, g = x -> x, y -> y + 1
print(f(1), g(1))

-- A call as body is a tail call.
const deep = n -> n == 0 ? "done" : deep2(n)
function deep2(n) return deep(n - 1) end
print(deep(1000))
local loop
loop = n -> n > 0 and loop2(n) or "end"
function loop2(n) return loop(n - 1) end
print(loop(50))
local tail
tail = |n| -> tail2(n)
function tail2(n) if n == 0 then return "tail" end return tail(n - 1) end
print(tail(100000))

-- Nested, currying, capturing and recursive.
print((a -> b -> c -> a + b + c)(1)(2)(3), (|a| -> |b| -> do return a * b end)(3)(4))
local n = 0
local inc = || -> do n += 1 return n end
inc() inc() print(n, inc())
local fib
fib = i -> i < 2 ? i : fib(i - 1) + fib(i - 2)
print(fib(15))

-- As arguments, methods and values.
local function map(l, fn) local r = {} for i, v in ipairs(l) do r[i] = fn(v) end return r end
print(table.concat(map({ 1, 2, 3 }, x -> x * x), " "), table.concat(map({ 1, 2, 3 }, |x| -> x % 2 == 0 ? "even" : "odd"), " "))
local list = { 3, 1, 2 }
table.sort(list, |a, b| -> a > b)
print(table.concat(list, " "))
local o = { v = 5, get = self -> self.v, set = |self, v| -> do self.v = v end }
o:set(6) print(o:get(), o?.:get())
print((x -> { x, y = x })(1).y, (x -> "s" .. x)(1), (x -> not x)(1), (x -> -x)(1), (s -> s:upper())("up"))

-- With the other new operators. || is "no parameters" where an operand starts, and "or" elsewhere.
print((nil || || -> 4)(), (false ? x -> 1 : x -> 2)(), (nil ?? x -> x)(3), (true && || -> 5)())
print((x -> x ?? "nil")(), (x -> x?.y)(), (x -> x | 1)(4), (|x| -> x ~ 1)(4), (|a, b| -> a | b)(1, 2))
print(true ? (|| -> o:get())() : 1, (true ? || -> do return o:get() end : 1)())

-- ... has no hidden arg, and the names of parameters can repeat.
arg = "global"
print((|...| -> arg)(1, 2), (|a, a| -> a)(1, 2))
local outer = function(...) return (|...| -> select("#", ...))(1, 2, 3), ... end
print(outer("a", "b"))

-- What debug says of them.
local info = debug.getinfo(add, "Su")
print(info.what, info.linedefined, info.lastlinedefined, info.nups)
local spread =
  |a,
   b|
  ->
  a
  + b
info = debug.getinfo(spread, "S") print(info.linedefined, info.lastlinedefined)
spread = x
  -> do
  return x
end
info = debug.getinfo(spread, "S") print(info.linedefined, info.lastlinedefined)
spread = x
->
x
info = debug.getinfo(spread, "S") print(info.linedefined, info.lastlinedefined)
print(pcall(x ->
  x.y.z, {}))
print(pcall(|| -> (error("message"))))
print(pcall(|| -> (error("message", 3))))

local function rejected(source)
  print((source:gsub("\n", " ")), select(2, loadstring(source, "=c")) or "compiles")
end
rejected "x -> x"
rejected "|x| -> x"
rejected "|| -> x"
rejected "(x -> x)(1)"
rejected "x = (a, b) -> 1"
rejected "x = (a) -> 1"
rejected "x = a.b -> 1"
rejected "x = 1 -> 2"
rejected "x = a - > 1"
rejected "x = a ->"
rejected "x = |a| 1"
rejected "x = |a, 1| -> 1"
rejected "x = |a,| -> 1"
rejected "x = |..., a| -> 1"
rejected "x = |a b| -> 1"
rejected "x = |a| -> do return 1"
rejected "x = |a|\n->\ndo\n return 1\n"
rejected "x = || -> n += 1"
rejected "x = || -> ..."
rejected "return function(...) return || -> ... end"
rejected "x = || -> return 1"
rejected "while 1 do x = || -> do continue end end"
rejected "x = || -> do goto l end ::l::"
rejected "x = a ? || -> o:m() : c"
rejected "local function || -> 1"
rejected "f x -> x"
