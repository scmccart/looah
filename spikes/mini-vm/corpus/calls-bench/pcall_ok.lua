-- 100k protected calls that succeed: the cost of entering pcall.
local function f(x) return x + 1 end
function bench()
  local s = 0
  for i = 1, 100000 do
    local ok, v = pcall(f, i)
    s = s + v
  end
  return s
end
