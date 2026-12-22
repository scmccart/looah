local function counter()
  local n = 0
  return function() n = n + 1; return n end
end
local c1, c2 = counter(), counter()
print(c1(), c1(), c1(), c2())
local fns = {}
for i = 1, 3 do fns[i] = function() return i end end
print(fns[1](), fns[2](), fns[3]())
local acc = {}
local k = 1
while k <= 3 do
  local captured = k * 10
  acc[k] = function() return captured end
  k = k + 1
end
print(acc[1](), acc[2](), acc[3]())
local function outer()
  local x = 1
  local function mid()
    local function inner() x = x + 1; return x end
    return inner
  end
  local f = mid()
  f(); f()
  return x
end
print(outer())
local shared = 0
local function inc() shared = shared + 1 end
local function get() return shared end
inc(); inc()
print(get(), shared)
for i = 1, 3 do
  local v = i
  if i == 2 then fns.brk = function() return v end break end
end
print(fns.brk())
