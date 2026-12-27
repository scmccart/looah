#!/usr/bin/env lua
-- Functions that CompiledScriptTests calls from .NET and from other scripts.
local M = { name = ... }

function M.think(x)
  frames()
  return x + 1
end

-- Yields in the middle of a loop, with a value on each side of the call.
function M.count(n)
  local sum = 0
  for i = 1, n do
    sum = sum + i * coroutine.yield(sum)
  end
  return sum
end

function M.fail(t)
  local x = 1
  return t.missing.field
end

function M.spin(n)
  local p = { x = 0, y = 1 }
  for i = 1, n do
    p.x = p.x + p.y * i % 7
    if p.x > 100 then p.x = p.x - 100 end
  end
  return p.x
end

function M.recurse(n)
  if n == 0 then return 0 end
  return 1 + M.recurse(n - 1)
end

return M
