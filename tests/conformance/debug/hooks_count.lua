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

local events = {}
debug.sethook(function(e, l) events[#events + 1] = e end, "l", 4)
local x = 1
x = x + 1
x = x + 1
debug.sethook()
print(table.concat(events, " "))
