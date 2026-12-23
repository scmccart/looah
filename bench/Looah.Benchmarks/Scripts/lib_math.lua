-- The math functions game scripts call every frame: a wave, distances, clamping and rounding. math.random is left out,
-- since each engine has its own generator and the results must agree.
local sin, cos, sqrt, abs = math.sin, math.cos, math.sqrt, math.abs
local floor, ceil, min, max = math.floor, math.ceil, math.min, math.max

function bench()
  local total = 0
  for i = 1, 20000 do
    local a = i * 0.01
    local x, y = floor(sin(a) * 100), ceil(cos(a) * 100)
    total = total + floor(sqrt(x * x + y * y)) + max(0, min(50, abs(x)))
  end
  return total
end
