-- needs: debug
-- Line events: on entering a function, on a new line, and on every jump back, as luaG_traceexec gives them.
local lines = {}
local function hook(event, line)
  lines[#lines + 1] = line
end

local function show(title)
  print(title .. ": " .. table.concat(lines, " "))
  lines = {}
end

debug.sethook(hook, "l")
local s = 0
for i = 1, 3 do
  s = s + i
end
debug.sethook()
show("numeric for")

debug.sethook(hook, "l")
for i = 1, 2 do s = s + i end
debug.sethook()
show("one-line for")

debug.sethook(hook, "l")
local n = 3
while n > 0 do
  n = n - 1
end
debug.sethook()
show("while")

debug.sethook(hook, "l")
repeat
  n = n + 1
until n >= 2
debug.sethook()
show("repeat")

debug.sethook(hook, "l")
for i = 1, 2 do
  for j = 1, 2 do
    s = s + i * j
  end
end
debug.sethook()
show("nested loops")

debug.sethook(hook, "l")
if s > 100 then
  s = 0
elseif s > 10 then
  s = 1
else
  s = 2
end
debug.sethook()
show("if")

local function f(x)
  local y = x * 2
  if y > 2 then
    return y
  end
  return 0
end

debug.sethook(hook, "l")
s = f(1)
s = f(2)
s = f(3) + f(4)
debug.sethook()
show("calls")

debug.sethook(hook, "l")
local t = {
  1,
  2,
  f(5),
}
s = t[1]
  + t[2]
  + t[3]
debug.sethook()
show("statements across lines")

local function g() return 1 end
debug.sethook(hook, "l")
s = g() + g()
debug.sethook()
show("one-line function")

debug.sethook(hook, "l")
for k, v in pairs({ 10 }) do
  s = v
end
debug.sethook()
show("generic for")

debug.sethook(hook, "l")
local k = 0
while true do
  k = k + 1
  if k == 2 then break end
end
debug.sethook()
show("break")

-- A generic for on one line with a Lua iterator: each step jumps back, so each gives the for's line again.
local function it(s, c) if c < 3 then return c + 1 end end
debug.sethook(hook, "l")
for i in it, nil, 0 do local x = i end
debug.sethook()
show("one-line generic for, Lua iterator")

debug.sethook(hook, "l")
for i in it, nil, 0 do
  local x = i
end
debug.sethook()
show("generic for, Lua iterator")

-- Conditionals: the jump a test takes is part of the test, and gives no line of its own.
debug.sethook(hook, "l")
for i = 1, 4 do
  if i > 2 then
    s = i
  elseif i == 1 then
    s = -i
  end
  s = i and s or 0
end
debug.sethook()
show("conditionals")

local cmp = setmetatable({}, { __lt = function(a, b) return true end, __le = function(a, b) return false end })
debug.sethook(hook, "l")
if cmp < cmp then
  s = 1
end
if cmp <= cmp then
  s = 2
end
debug.sethook()
show("metamethod comparisons")
