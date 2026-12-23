-- needs: debug
-- debug.getlocal on a C (.NET) function's frame: its arguments, as "(*temporary)".
-- Prints its arguments, with tables and functions shown by type, since their addresses vary.
local function out(...)
  local t = {}
  for i = 1, select("#", ...) do
    local v = select(i, ...)
    t[i] = (type(v) == "table" or type(v) == "function") and type(v) or tostring(v)
  end
  print(table.concat(t, "\t"))
end
for i = -1, 4 do out(i, debug.getlocal(0, i)) end
out(debug.getlocal(0, 2, "third"))
out(debug.getlocal(0, 3, "third"))
out(debug.getlocal(0, 4, "third"))

-- The function a callback runs under, and pcall, which has handed all of its arguments on.
string.gsub("subject", "ubj", function()
  for i = 1, 3 do out("gsub", debug.getlocal(2, i)) end
end)
table.sort({3, 1}, function(x, y)
  for i = 1, 2 do out("sort", debug.getlocal(2, i)) end
  out(debug.getlocal(2, 0))
  return x < y
end)
pcall(function() out("pcall", debug.getlocal(2, 1)) end, "argument")

-- A coroutine waiting in a yield shows nothing of it; one waiting on a resume shows resume's arguments.
local co = coroutine.create(function(x) coroutine.yield("a", x) end)
coroutine.resume(co, 5)
out(debug.getlocal(co, 0, 1))
out(debug.getlocal(co, 1, 1))
local outer
outer = coroutine.create(function()
  coroutine.resume(coroutine.create(function() out(type(select(2, debug.getlocal(outer, 0, 1)))) end))
end)
coroutine.resume(outer)
