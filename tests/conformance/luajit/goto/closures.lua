-- A goto that leaves a block whose locals a closure captured closes them, as break does, so every closure keeps its
-- own iteration's value (add-luajit-extensions D2: JMP's close level).
local function values(fns)
  local t = {}
  for i = 1, #fns do t[i] = tostring(fns[i]()) end
  return table.concat(t, " ")
end

-- The continue idiom with a captured local.
local fns = {}
for i = 1, 4 do
  local x = i * 10
  fns[#fns + 1] = function() return x end
  if i % 2 == 0 then goto continue end
  x = x + 1
  ::continue::
end
print(values(fns))

-- A loop built from a backward goto at a function's top level.
local function backward()
  local out = {}
  local i = 1
  ::top::
  local x = i
  out[i] = function() return x end
  i = i + 1
  if i <= 3 then goto top end
  return out
end
print(values(backward()))

-- The same in a nested block, and in a while loop's body.
do
  local out, i = {}, 1
  ::again::
  do
    local y = i * 2
    out[i] = function() return y end
  end
  i = i + 1
  if i <= 3 then goto again end
  print(values(out))
end

do
  local out, i = {}, 0
  while i < 3 do
    i = i + 1
    ::retry::
    local z = i
    out[#out + 1] = function() return z end
    if #out == 1 then goto retry end
  end
  print(values(out))
end

-- Leaving several blocks at once, from inside a closure-capturing inner block.
do
  local out = {}
  for a = 1, 3 do
    local outer = a
    for b = 1, 3 do
      local inner = a * 10 + b
      out[#out + 1] = function() return outer .. ":" .. inner end
      if b == 2 then goto nexta end
    end
    ::nexta::
  end
  print(values(out))
end

-- After the jump, the captured variable is independent of the register it lived in.
do
  local f
  do
    local v = "first"
    f = function() return v end
    goto out
  end
  ::out::
  local w = "second"
  print(f(), w)
end

-- repeat ... until, whose condition sees the body's locals.
do
  local out, n = {}, 0
  repeat
    n = n + 1
    local r = n
    out[n] = function() return r end
    if n == 2 then goto skip end
    r = r + 100
    ::skip::
  until n == 3
  print(values(out))
end

-- Upvalues shared between closures of the same iteration stay shared.
do
  local gets, sets = {}, {}
  for i = 1, 3 do
    local s = i
    gets[i] = function() return s end
    sets[i] = function(v) s = v end
    if i ~= 2 then goto continue end
    sets[i](20)
    ::continue::
  end
  sets[3](30)
  print(values(gets))
end

-- A goto in a function nested in a loop doesn't disturb the loop's closures.
do
  local out = {}
  for i = 1, 3 do
    local c = i
    out[i] = function()
      local k = 0
      ::l::
      k = k + 1
      if k < c then goto l end
      return k
    end
  end
  print(values(out))
end
