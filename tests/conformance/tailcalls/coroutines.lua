-- needs: coroutine
-- Tail calls inside a coroutine that yields part-way down the chain (tail-call spike).
local function walk(n)
  if n == 0 then return "bottom" end
  if n % 250000 == 0 then coroutine.yield(n) end
  return walk(n - 1)
end
local co = coroutine.wrap(function() return walk(1000000) end)
for i = 1, 5 do print(i, co()) end

-- The coroutine body itself makes the tail call.
local co2 = coroutine.create(function(n) return walk(n) end)
-- (mini-vm passes one result of a call used as the last argument, so results go through locals.)
local ok, v = coroutine.resume(co2, 500000) print(ok, v)
ok, v = coroutine.resume(co2) print(ok, v)
ok, v = coroutine.resume(co2) print(ok, v)
print(coroutine.status(co2))
