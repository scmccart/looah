-- Tail calls: a three-state machine whose states hand over with `return next(...)`, as parsers and AI scripts do.
local idle, walk, run
function idle(n, acc)
  if n == 0 then return acc end
  if n % 3 == 0 then return walk(n - 1, acc + 1) end
  return run(n - 1, acc + 2)
end
function walk(n, acc)
  if n == 0 then return acc end
  return idle(n - 1, acc + 3)
end
function run(n, acc)
  if n == 0 then return acc end
  return walk(n - 1, acc + 0.5)
end
function bench()
  local s = 0
  for i = 1, 30 do s = s + idle(100000 + i, 0) end
  return s
end
