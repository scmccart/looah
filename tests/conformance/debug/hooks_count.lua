-- needs: debug
-- Count events: every n instructions of Lua functions, the countdown running across calls; and gethook.
local count = 0
local function hook(event)
  count = count + 1
end

local function work(n)
  local s = 0
  for i = 1, n do
    s = s + i % 3
  end
  return s
end

for _, every in ipairs({ 1, 2, 7, 100 }) do
  count = 0
  debug.sethook(hook, "", every)
  local s = work(100)
  debug.sethook()
  print("every " .. every .. ": " .. count)
end

count = 0
debug.sethook(hook, "", 100)
for i = 1, 10000 do end
debug.sethook()
print("10000 iterations, every 100: " .. count)

debug.sethook(hook, "", 3)
local h, mask, n = debug.gethook()
debug.sethook()
print(h == hook, mask, n)

debug.sethook(hook, "crl", 5)
h, mask, n = debug.gethook()
debug.sethook()
print(h == hook, mask, n)

debug.sethook(hook, "lc")
h, mask, n = debug.gethook()
debug.sethook()
print(h == hook, mask, n)

print(debug.gethook())

-- What sethook stores: the function with an empty mask, and the count as given.
debug.sethook(hook, "", 0)
h, mask, n = debug.gethook()
print(h == hook, mask, n)
debug.sethook(hook, "c", -5)
h, mask, n = debug.gethook()
debug.sethook()
print(h == hook, mask, n)

-- A test and the jump it takes are one instruction.
count = 0
local x
debug.sethook(hook, "", 1)
for i = 1, 10 do if i > 5 then x = i end end
debug.sethook()
print("conditionals, every 1: " .. count)

count = 0
debug.sethook(hook, "", 1)
for i = 1, 10 do
  local a = i == 3 or i < 2 or i <= 1
  if not a then x = a end
  if x == nil then x = 1 end
end
debug.sethook()
print("tests and testsets, every 1: " .. count)

local mt = { __eq = function() return true end, __lt = function() return false end, __le = function() return true end }
local p, q = setmetatable({}, mt), setmetatable({}, mt)
count = 0
debug.sethook(hook, "", 1)
for i = 1, 5 do
  if p == q then x = 1 end
  if p < q then x = 2 end
  if p <= q then x = 3 end
end
debug.sethook()
print("metamethod comparisons, every 1: " .. count)

count = 0
local function it(s, c) if c < 5 then return c + 1 end end
debug.sethook(hook, "", 1)
for i in it, nil, 0 do x = i end
debug.sethook()
print("generic for, every 1: " .. count)

local events = {}
debug.sethook(function(e, l) events[#events + 1] = e end, "l", 4)
local x = 1
x = x + 1
x = x + 1
debug.sethook()
print(table.concat(events, " "))
