-- Recursive calls: call/return overhead and comparisons.
local function fib(n)
  if n < 2 then return n end
  return fib(n - 1) + fib(n - 2)
end
function bench() return fib(27) end
