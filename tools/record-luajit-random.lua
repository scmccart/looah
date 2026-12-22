-- Prints LuaJIT 2.1's math.random sequences for RandomSequenceTests (add-table-and-math-libraries open question 1).
-- Run by tools/record-luajit-random.sh in a fresh process, so the first block is the generator's unseeded state.
--
-- Each block is a header, "seed <label>", then 1,000 values of math.random() as %.17g (which round-trips a double),
-- then a line "range" and 20 values of math.random(1, 100), then 20 of math.random(7) and of math.random(-5, 5).
local function block(label)
  print("seed " .. label)
  for _ = 1, 1000 do
    print(string.format("%.17g", math.random()))
  end
  local ranges = {}
  for _ = 1, 20 do ranges[#ranges + 1] = string.format("%d", math.random(1, 100)) end
  for _ = 1, 20 do ranges[#ranges + 1] = string.format("%d", math.random(7)) end
  for _ = 1, 20 do ranges[#ranges + 1] = string.format("%d", math.random(-5, 5)) end
  print("range " .. table.concat(ranges, " "))
end

block("none")
for _, seed in ipairs({ 0, 1, 42, -1.5, 2 ^ 53, 0.25, -1e300 }) do
  math.randomseed(seed)
  block(string.format("%.17g", seed))
end
