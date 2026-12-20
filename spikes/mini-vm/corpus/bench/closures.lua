-- Closure creation, upvalue reads and writes, calls through locals.
function bench()
  local function makeAdder(n)
    local total = 0
    return function(x)
      total = total + x + n
      return total
    end
  end
  local result = 0
  for i = 1, 20000 do
    local add = makeAdder(i)
    for j = 1, 10 do result = result + add(j) end
  end
  return result % 1000000007
end
