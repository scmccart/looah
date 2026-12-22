-- Records how PUC-Rio Lua 5.1.5 on glibc formats doubles with %e, %f and %g (testing R1), for
-- Looah.StdLib.Tests/FormatPropertyTests (add-string-library D7, task 4.2). CI doesn't run this: the output is committed.
--
--   FormatDigests.txt   one line per value: the value as %.17g (which reads back exactly), whether every precision
--                       0-99 was used ("all") or the spread below ("spread"), then for each of %.Ne, %.Nf and %.Ng a
--                       digest of the outputs at those precisions in order, each followed by a newline
--   FormatText.txt      for a few values, every output at every precision: value, format, output, tab-separated
--
-- The digest is h = (h * 31 + byte) % 2147483647 from h = 0, exact in doubles. Recording the full text of a corpus this
-- size would be hundreds of megabytes, so only the digests are kept; FormatText.txt shows the text where they differ.
-- Infinities and NaN are left out: the conformance script string/format.lua covers them.
--
-- Usage: tools/record-format-fixtures.sh, or lua5.1 tools/record-format-numbers.lua OUTPUT_DIRECTORY (seconds)
local out = assert(arg[1], "usage: lua5.1 record-format-numbers.lua OUTPUT_DIRECTORY")
local byte, format, ldexp = string.byte, string.format, math.ldexp
local M = 2147483647

local values, seen = {}, {}
local function add(x, all)
  local key = format("%.17g", x)
  if x ~= x or x == 1/0 or x == -1/0 or seen[key] then return end
  seen[key] = true
  values[#values + 1] = { x = x, key = key, all = all }
end

-- Boundaries and ties, at every precision.
local zero = 0
for _, x in ipairs { 0, -zero, 1, -1, 0.1, 0.2, 0.3, 1/3, 2/3, -2/3, 0.125, 0.375, 0.625, 9.5, 99.5, 999999.5,
    2^53, 2^53 + 2, 2^63, 2^64, 1e15 + 0.5, 1e16, 123.456, -123.456, 1e-5, 0.000123456, 1.7976931348623157e308,
    2.2250738585072014e-308, 2.2250738585072009e-308, 4.9406564584124654e-324, 1e21, 1e22, 1e23, 1e-300 } do
  add(x, true)
end
for k = 0, 40 do add(k + 0.5, true); add(-(k + 0.5), true) end           -- ties for %.0f and %.Ne
for k = 1, 40 do add(k / 8, true); add(k / 1024, true) end                -- ties at 3 and 10 decimals
for k = 1, 30 do add(100000000000000 + 10 * k + 5, true) end              -- ties at the 15th significant digit
for k = 1, 30 do add(2^53 - k, true); add(10^(k % 23) * (1 - 2^-53), true) end

-- Every power of two and ten a double holds, and the neighbours of the tens, at the spread of precisions.
for k = -1074, 1023 do add(ldexp(1, k), false) end
for k = -323, 308 do
  local p = tonumber("1e" .. k)
  add(p, false); add(-p, false); add(p * (1 + 2^-52), false); add(p * (1 - 2^-53), false)
end

-- Pseudo-random doubles from the Park-Miller generator, exact in doubles: a 53-bit significand and a sign, with an
-- exponent over the whole range for half and near 1 for the other half. All precisions.
local seed = 20261222
local function next()
  seed = (16807 * seed) % M
  return seed
end
for i = 1, 8000 do
  local m = 2^52 + (next() % 2^26) * 2^26 + (next() % 2^26)
  local e = i % 2 == 0 and (next() % 2098) - 1074 - 52 or (next() % 120) - 60 - 52
  local x = ldexp(m, e)
  if next() % 2 == 0 then x = -x end
  add(x, true)
end

local spread = { 0, 1, 2, 3, 4, 5, 6, 7, 9, 10, 13, 14, 15, 16, 17, 18, 20, 25, 30, 40, 50, 60, 70, 80, 90, 98, 99 }
local every = {}
for p = 0, 99 do every[#every + 1] = p end

local function digest(conversion, x, precisions)
  local h = 0
  for _, p in ipairs(precisions) do
    local s = format("%." .. p .. conversion, x)
    for k = 1, #s do h = (h * 31 + byte(s, k)) % M end
    h = (h * 31 + 10) % M
  end
  return h
end

local f = assert(io.open(out .. "/FormatDigests.txt", "wb"))
for _, v in ipairs(values) do
  local precisions = v.all and every or spread
  f:write(v.key, "\t", v.all and "all" or "spread", "\t", digest("e", v.x, precisions), "\t", digest("f", v.x, precisions),
    "\t", digest("g", v.x, precisions), "\n")
end
f:close()

local t = assert(io.open(out .. "/FormatText.txt", "wb"))
for _, x in ipairs { 0.1, 1/3, -2/3, 0.5, 2.5, 0.125, 9.5, 1e15 + 0.5, 123.456, 1e-5, 4.9406564584124654e-324,
    2.2250738585072014e-308, 1.7976931348623157e308, 1e21, 1e23, 2^63, 999999.5, 100000000000005 } do
  for p = 0, 99 do
    for _, conversion in ipairs { "e", "f", "g" } do
      local spec = "%." .. p .. conversion
      t:write(format("%.17g", x), "\t", spec, "\t", format(spec, x), "\n")
    end
  end
end
t:close()
print(#values .. " values")
