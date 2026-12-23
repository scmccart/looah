-- goto and labels as LuaJIT 2.1 runs them in its default (5.1) mode: the continue idiom in every loop, backward
-- jumps, nesting and goto as an ordinary name (add-luajit-extensions D2).
local out = {}
for i = 1, 10 do
  if i % 2 == 1 then goto continue end
  out[#out + 1] = i
  ::continue::
end
print(table.concat(out, " "))

out = {}
for k, v in ipairs({ "a", "b", "c", "d" }) do
  if v == "b" then goto next end
  out[#out + 1] = k .. v
  ::next::
end
print(table.concat(out, " "))

local i = 0
out = {}
while i < 6 do
  i = i + 1
  if i == 3 then goto skip end
  out[#out + 1] = i
  ::skip::
end
print(table.concat(out, " "))

i = 0
out = {}
repeat
  i = i + 1
  if i == 2 then goto skip end
  out[#out + 1] = i
  ::skip::
until i >= 4
print(table.concat(out, " "))

-- A loop made of a backward goto.
local n = 0
::top::
n = n + 1
if n < 5 then goto top end
print("n", n)

-- Out of nested loops at once.
for a = 1, 3 do
  for b = 1, 3 do
    if a * b == 4 then
      print("found", a, b)
      goto done
    end
  end
end
::done::

-- Forward over code, and several labels in a row.
do
  goto l2
  print("skipped")
  ::l1:: ::l2:: ;
  print("after labels")
end

-- Jumps out of a block to a label in an enclosing one, and back.
do
  local s = 0
  ::again::
  do
    s = s + 1
    if s < 3 then goto again end
  end
  print("s", s)
end

-- A label of an outer function isn't visible inside a nested one; each function has its own.
local function f(x)
  if x then goto yes end
  do return "no" end
  ::yes::
  return "yes"
end
print(f(true), f(false))

-- The same name in sibling and nested blocks.
do ::l:: end
do ::l:: end
do
  goto l
  do ::l:: print("inner, not reached") end
  ::l::
  print("outer l")
end

-- goto is an ordinary name everywhere else.
local goto = 1
print(goto)
goto = goto + 1
print(goto)
local t = { goto = 3 }
t.goto = t.goto + 1
print(t.goto, t["goto"])
local function g(goto) return goto end
print(g(5))
do
  goto goto
  print("not reached")
  ::goto::
end
print(type(loadstring("goto = nil")), type(loadstring("goto(1)")), type(loadstring("goto.x = 1")))
print(loadstring("goto 1", "=g"))
print(loadstring("goto", "=g"))
