-- require of modules already loaded, as scripts that call it inside functions do, and a call into each.
for i = 1, 8 do
  package.loaded["game.part" .. i] = { value = function(n) return n + i end }
end

local names = {}
for i = 1, 8 do names[i] = "game.part" .. i end

function bench()
  local total = 0
  for i = 1, 20000 do
    total = total + require(names[i % 8 + 1]).value(i)
  end
  return total
end
