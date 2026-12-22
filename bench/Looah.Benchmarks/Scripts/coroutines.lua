-- Coroutines: resume and yield passing values, and wrap generators created, run to the end and dropped.
local function gen(n)
  return coroutine.wrap(function() for i = 1, n do coroutine.yield(i) end end)
end

local echo = coroutine.create(function(a) while true do a = coroutine.yield(a * 2) end end)

function bench()
  local s = 0
  for i = 1, 10000 do
    local _, v = coroutine.resume(echo, i)
    s = s + v
  end
  for _ = 1, 100 do
    for v in gen(100) do s = s + v end
  end
  return s
end
