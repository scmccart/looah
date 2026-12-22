-- 10k protected calls whose Lua function raises: an exception round trip each.
local function f(x) error("bad") end
function bench()
  local n = 0
  for i = 1, 10000 do
    local ok, e = pcall(f, i)
    if not ok then n = n + 1 end
  end
  return n
end
