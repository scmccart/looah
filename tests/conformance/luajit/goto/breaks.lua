-- Leaving a block closes a local that a closure captured later in the source, when a backward goto comes back to the
-- way out (D-076). Without goto that can't happen, so Lua 5.1 decides a break's close when it parses the break.

-- The simplest case: y reuses x's register.
do
  local f
  while true do
    local x = "captured"
    ::top::
    if f then break end
    f = function() return x end
    goto top
  end
  local y = "clobbered"
  print(f(), y)
end

-- One closure per iteration of an outer loop, each with its own variable.
do
  local fs = {}
  for i = 1, 3 do
    local n = 0
    while true do
      local v = i * 10
      ::again::
      if n > 0 then break end
      n = 1
      fs[i] = function() v = v + 1 return v end
      goto again
    end
    local w = "w" .. i
  end
  print(fs[1](), fs[2](), fs[3](), fs[1]())
end

-- The loop variables of both kinds of for, and repeat.
do
  local f
  for i = 5, 9 do
    ::top::
    if f then break end
    f = function() i = i + 1 return i end
    goto top
  end
  local a, b, c, d = "a", "b", "c", "d"
  print(f(), f(), a, b, c, d)
end
do
  local f
  for k, v in pairs({ key = "value" }) do
    ::top::
    if f then break end
    f = function() return k, v end
    goto top
  end
  local a, b, c, d, e = "a", "b", "c", "d", "e"
  print(f())
end
do
  local f
  repeat
    local x = "repeat"
    ::top::
    if f then break end
    f = function() return x end
    goto top
  until false
  local y = "clobbered"
  print(f())
end

-- The captured local is in a block between the break and its loop, or around the label.
do
  local f
  while true do
    do
      local x = "middle"
      do
        ::top::
        if f then break end
        do f = function() return x end end
        goto top
      end
    end
  end
  local y = "clobbered"
  print(f())
end

-- Two breaks, and a break in a nested loop, which leaves only that loop.
do
  local f, g, n = nil, nil, 0
  while true do
    local x = "outer"
    ::top::
    n = n + 1
    if n == 3 then break end
    if n > 10 then break end
    for _ = 1, 2 do
      local y = "inner" .. n
      ::again::
      if g then break end
      g = function() return y end
      goto again
    end
    f = function() return x end
    goto top
  end
  local a, b, c, d, e, h = 1, 2, 3, 4, 5, 6
  print(f(), g(), n)
end

-- The other ways out of the block, reached the same way: a goto, a return, a tail call and the block's end.
do
  local f
  do
    local x = "goto"
    ::top::
    if f then goto out end
    f = function() return x end
    goto top
  end
  ::out::
  local y = "clobbered"
  print(f())
end
do
  local function id(...) return ... end
  local function get(tail)
    local f
    local x = "return"
    ::top::
    if f then
      if tail then return id(f) end
      return f
    end
    f = function() return x end
    goto top
  end
  local f, g = get(false), get(true)
  print(f(), g(), f ~= g)
end
do
  local f
  do
    local x = "end"
    ::top::
    if not f then
      f = function() return x end
      goto top
    end
  end
  local y = "clobbered"
  print(f())
end
do
  local fs, n = {}, 0
  repeat
    local x = n
    ::top::
    if not fs[n] then
      fs[n] = function() return x end
      goto top
    end
    n = n + 1
  until x == 2
  local y = "clobbered"
  print(fs[0](), fs[1](), fs[2]())
end

-- A backward goto to a label in an outer block, past a capture below it.
do
  local f, n = nil, 0
  do
    ::top::
    local x = "x" .. n
    do
      local z = "z" .. n
      n = n + 1
      if n == 1 then goto top end
      if n == 3 then goto done end
      f = f or function() return x, z end
      goto top
    end
  end
  ::done::
  local y, w = "clobbered", "clobbered"
  print(f())
end
