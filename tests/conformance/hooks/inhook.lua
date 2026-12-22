-- needs: debug
-- Inside a hook: hooks are off, the hook can be cleared or replaced, and a hook can call functions.
local events = {}

local function show(title)
  print(title .. ": " .. table.concat(events, ", "))
  events = {}
end

local function helper(x) return x end

-- Calls inside the hook give no events.
debug.sethook(function(e, l)
  events[#events + 1] = helper(e) .. (l and (" " .. l) or "")
end, "crl")
local s = helper(1)
debug.sethook()
show("hook calls a function")

-- A hook that clears itself after three events.
local n = 0
debug.sethook(function(e, l)
  n = n + 1
  events[#events + 1] = e .. " " .. tostring(l)
  if n == 3 then debug.sethook() end
end, "l")
s = 1
s = 2
s = 3
s = 4
s = 5
show("cleared inside")
print(debug.gethook())

-- A hook that replaces itself with another, for other events.
local function second(e, l)
  events[#events + 1] = "second " .. e .. (l and (" " .. l) or "")
end
debug.sethook(function(e, l)
  events[#events + 1] = "first " .. e .. " " .. l
  debug.sethook(second, "cr")
end, "l")
s = helper(2)
s = helper(3)
debug.sethook()
show("replaced inside")

-- The count keeps running inside the hook: its own instructions count.
n = 0
debug.sethook(function()
  n = n + 1
  local a = 1
  a = a + 1
  a = a + 1
  a = a + 1
end, "", 2)
for i = 1, 20 do end
debug.sethook()
print("count with a busy hook: " .. n)

-- A hook set from inside a function called by a library function (table.sort's comparator).
local t = { 3, 1, 2 }
local set = false
table.sort(t, function(a, b)
  if not set then
    set = true
    debug.sethook(function(e, l) events[#events + 1] = e .. " " .. tostring(l) end, "l")
  end
  return a < b
end)
s = 1
debug.sethook()
show("set in a sort comparator")
