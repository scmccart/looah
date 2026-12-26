-- continue (add-luajit-3-syntax D6).
local function list(f) local r = {} f(function(v) r[#r + 1] = tostring(v) end) print(table.concat(r, " ")) end

-- Every loop goes to its next step.
list(function(out) for i = 1, 6 do if i % 2 == 0 then continue end out(i) end end)
list(function(out) for i, v in ipairs { "a", "b", "c" } do if v == "b" then continue end out(i .. v) end end)
list(function(out) local i = 0 while i < 6 do i += 1 if i == 3 then continue end out(i) end end)
list(function(out) local i = 0 repeat i += 1 if i == 3 then continue end out(i) until i >= 5 end)
list(function(out) local i = 0 repeat i += 1 if i > 3 then continue end out(i) until i == 5 end)
list(function(out) for i = 3, 1, -1 do out(i) continue end end)
list(function(out) for i = 1, 3 do do do if i == 2 then continue end end out(i) end end end)
list(function(out) for i = 1, 4 do if i == 1 then continue elseif i == 2 then out "two" continue else out(i) end out "end" end end)

-- The innermost one.
list(function(out)
  for i = 1, 3 do
    for j = 1, 3 do
      if j == i then continue end
      out(i .. j)
    end
    if i == 2 then continue end
    out("i" .. i)
  end
end)
list(function(out)
  for i = 1, 5 do
    if i == 2 then continue end
    if i == 4 then break end
    out(i)
  end
end)

-- Captured locals are new in every iteration, whichever way it ended.
local fs = {}
for i = 1, 4 do
  local x = i * 10
  fs[#fs + 1] = function() x += 1 return i, x end
  if i % 2 == 0 then continue end
  local y = x
  fs[#fs + 1] = function() y += 100 return i, y end
end
for _, f in ipairs(fs) do local i, x = f() io.write(i, ":", x, " ") i, x = f() io.write(i, ":", x, " ") end
print()
fs = {}
local n = 0
while n < 3 do
  n += 1
  local x = n
  do
    local y = n * 2
    fs[n] = function() x += 1 y += 1 return x .. "," .. y end
    if n == 2 then continue end
  end
end
print(fs[1](), fs[2](), fs[3](), fs[1]())
fs = {}
n = 0
repeat
  n += 1
  local x = n
  fs[n] = function() x += 1 return x end
  if n < 3 then continue end
until fs[n]() == 4
print(#fs, fs[1](), fs[2](), fs[3]())

-- In repeat, a local after it is fine if the condition can't see it, and before it if it can.
n = 0
repeat
  n += 1
  local seen = n
  if n == 2 then continue end
  do local hidden = n end
until seen >= 4
print(n)

-- With break, goto and labels in one loop.
list(function(out)
  for i = 1, 6 do
    if i == 1 then goto next end
    if i == 2 then continue end
    if i == 5 then break end
    out(i)
    ::next::
  end
end)
list(function(out)
  local i = 0
  ::top::
  i += 1
  while i < 5 do
    local x = i
    local f = function() return x end
    i += 1
    if x == 2 then continue end
    if x == 3 then goto top end
    out(f())
  end
  out(i)
end)

-- The word is still a name wherever a 5.1 name can be.
do
  local continue = 1
  continue = continue + 1
  print(continue, ({ continue = 3 }).continue)
  local t = { continue = function(self, v) return v end }
  t.continue(t, 1) t:continue(2) print(t:continue(4))
  function continue() return "called" end
  print(continue())
  continue()
  goto continue
  do print "never" end
  ::continue::
  local continue, other = { 1 }, 2
  continue[1], other = other, continue[1]
  print(continue[1], other)
end
for i = 1, 2 do local continue = i print(continue) continue end
for i = 1, 2 do continue; end
for i = 1, 2 do continue;;; end
for i = 1, 2 do ::continue:: continue end
print(pcall(loadstring "for i = 1, 2 do local function f() for j = 1, 2 do continue end return i end f() continue end return 'ok'"))
