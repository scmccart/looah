-- Create 10k coroutines, each resumed twice to completion: creation and teardown cost.
function bench()
  local s = 0
  for i = 1, 10000 do
    local co = coroutine.create(function(a) local b = coroutine.yield(a + 1) return a + b end)
    local ok, x = coroutine.resume(co, i)
    local ok2, y = coroutine.resume(co, x)
    s = s + y
  end
  return s
end
