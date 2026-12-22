-- needs: debug
-- debug.getlocal and setlocal (§5.9): locals by index as declared, internal locals, temporaries, and errors.
-- Prints its arguments, with tables and functions shown by type, since their addresses vary.
local function out(...)
  local t = {}
  for i = 1, select("#", ...) do
    local v = select(i, ...)
    t[i] = (type(v) == "table" or type(v) == "function") and type(v) or tostring(v)
  end
  print(table.concat(t, "\t"))
end
local function h(a, b, ...)
  local x = a + 1
  for i = 1, 2 do
    local y = i * 10
    for j = 1, 9 do out(i, j, debug.getlocal(1, j)) end
  end
  out(debug.setlocal(1, 4, 99), x)
  out(debug.setlocal(1, 50, 99))
  return x
end
h(1, 2, 3, 4)

local function v(...)
  local n = select("#", ...)
  out(debug.getlocal(1, 1))
  out(debug.getlocal(1, 2))
end
v(1, 2, 3)

local function caller()
  local secret = "s"
  local other = 42
  local function peek()
    out(debug.getlocal(2, 1))
    out(debug.getlocal(2, 2))
    out(debug.setlocal(2, 2, 43))
  end
  peek()
  out(other)
end
caller()

local function temporaries()
  local a = 1
  out(a, debug.getlocal(1, 2))
end
temporaries()

local function shadow()
  local x = 1
  do
    local x = 2
    out(debug.getlocal(1, 1))
    out(debug.getlocal(1, 2))
  end
  out(debug.getlocal(1, 2))
end
shadow()

local captured = 1
local function reader() return captured end
out(debug.setlocal(1, 1, 5), captured, reader())

out(debug.getlocal(1, 0))
out(debug.getlocal(1, -1))
out(debug.getlocal(-1, 1))
out(pcall(debug.getlocal, 100, 1))
out(pcall(debug.getlocal, 1))
out(pcall(debug.getlocal, "x", 1))
out(pcall(debug.setlocal, 1, 1))
out(pcall(debug.setlocal, 100, 1, 1))
out(pcall(debug.setlocal, 1))
