-- A gmatch tokenizer over 40 KB of code-like text: words, then numbers converted.
local src = string.rep("local x = foo(12, 3.5) + bar[\"k\"] -- c\n", 1000)

function bench()
  local count, sum = 0, 0
  for token in src:gmatch("%S+") do
    count = count + 1
    sum = sum + #token
  end
  for number in src:gmatch("%d+%.?%d*") do
    sum = sum + tonumber(number)
  end
  return count + sum
end
