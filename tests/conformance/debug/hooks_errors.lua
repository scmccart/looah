-- needs: debug
-- An error in a hook propagates from the hooked instruction, and pcall around the code catches it; the hook is
-- still set afterwards, and running again.
local function boom(e, l)
  if l == 12 then error("hook failed at " .. l) end
end

local function body()
  local x = 1
  x = x + 1
  x = x + 1
  x = x + 1
  return x
end

debug.sethook(boom, "l")
print(pcall(body))
debug.sethook()

debug.sethook(function(e, l)
  if l == 12 then error("at level 2", 2) end
end, "l")
print(pcall(body))
debug.sethook()

local calls = 0
debug.sethook(function(e)
  calls = calls + 1
  if calls == 2 then error({ code = 7 }) end
end, "c")
local ok, e = pcall(body)
debug.sethook()
print(ok, type(e), e.code)

-- The hook stays set after its error, and hooks are on again.
local lines = {}
debug.sethook(function(e, l)
  lines[#lines + 1] = l
  if #lines == 2 then error("second line") end
end, "l")
ok, e = pcall(body)
local y = 1
debug.sethook()
print(ok, e, table.concat(lines, " "))

-- A return hook that fails (armed after sethook's own return event).
local armed = false
debug.sethook(function(e)
  if armed and e == "return" then armed = false; error("in return", 0) end
end, "r")
armed = true
print(pcall(body))
debug.sethook()

-- Errors inside pcall inside a hooked function, with the error caught there.
local events = {}
debug.sethook(function(e, l) events[#events + 1] = l and (e .. " " .. l) or e end, "crl")
ok = pcall(function()
  local z = 1
  error("inner")
end)
local w = 2
debug.sethook()
print(ok, table.concat(events, ", "))
