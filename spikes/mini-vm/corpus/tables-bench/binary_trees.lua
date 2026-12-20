-- binary-trees: allocation-heavy small tables (table spike). Written for this spike.
local function bottomUp(depth)
  if depth == 0 then return {} end
  depth = depth - 1
  return {bottomUp(depth), bottomUp(depth)}
end
local function check(tree)
  if tree[1] then return 1 + check(tree[1]) + check(tree[2]) end
  return 1
end
function bench()
  local maxDepth = 12
  local minDepth = 4
  local s = check(bottomUp(maxDepth + 1))
  local longLived = bottomUp(maxDepth)
  for depth = minDepth, maxDepth, 2 do
    local iters = 2 ^ (maxDepth - depth + minDepth)
    local c = 0
    for i = 1, iters do c = c + check(bottomUp(depth)) end
    s = s + c
  end
  return s + check(longLived)
end
