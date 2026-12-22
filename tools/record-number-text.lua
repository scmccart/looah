-- Records how PUC-Rio Lua 5.1.5 converts between numbers and text (testing R1), for Looah.Frontend.Tests (Fixtures/NumberText).
--
--   NumberFormat.txt   input as %.17g (which reads back exactly), a tab, then tostring(input), which is %.14g
--   ToNumber.txt       input as hex bytes ("-" for the empty string), a tab, then tonumber(input) as %.17g, or nil
--
-- NaN is left out of NumberFormat.txt: PUC-Rio prints its sign through the C library, and looah prints "nan" as
-- LuaJIT does (lua-values spec). Usage: lua5.1 tools/record-number-text.lua OUTPUT_DIRECTORY
local out = assert(arg[1], "usage: lua5.1 record-number-text.lua OUTPUT_DIRECTORY")
math.randomseed(20261221)

-- NumberFormat ---------------------------------------------------------------------------------------------------

local values = {}
local function add(x) values[#values + 1] = x end

for _, x in ipairs { 0, -0, 1, -1, 0.1, 1/3, 2^53, 2^53 + 1, 2^63, 1e14, 1e15, 1e100, 1e-4, 1e-5, 0.00012345,
    99999999999999, 99999999999999.5, 999999999999995, 9999999999999.95, 0.000099999999999995,
    1.7976931348623157e308, 2.2250738585072014e-308, 4.9406564584124654e-324, 1/0, -1/0, 123.456, -123.456 } do
  add(x)
end
local zero = 0
add(-zero)   -- a -0 constant would fold into 0

-- Every power of ten a double can hold approximately, and its neighbours.
for k = -323, 308 do
  local p = tonumber("1e" .. k)
  add(p); add(-p); add(p * (1 + 2^-52)); add(p * (1 - 2^-53))
end

-- Exact ties at the 14th significant digit: 15-digit integers ending in 5, n.5 for 14-digit n, n.25 for 13-digit n.
for _ = 1, 1500 do
  local n = 1e13 + math.floor(math.random() * 8.9e13)   -- math.random(m, n) takes C ints in 5.1
  add(n * 10 + 5)
  add(n + 0.5)
  add(math.floor(n / 10) + 0.25)
  add(math.floor(n / 10) + 0.75)
end

-- Integers around the 1e14 switch to exponent form, and small integers.
for i = -50, 50 do add(1e14 + i); add(-1e14 - i); add(i) end

-- Random doubles over the whole exponent range, and random short decimals.
for _ = 1, 4000 do
  add(math.ldexp(math.random(), math.random(-1074, 1023)))
  add(-math.ldexp(math.random(), math.random(-60, 60)))
  add(math.random(-99999, 99999) / 10 ^ math.random(0, 8))
end

local f = assert(io.open(out .. "/NumberFormat.txt", "w"))
for _, x in ipairs(values) do
  f:write(string.format("%.17g", x), "\t", tostring(x), "\n")
end
f:close()

-- ToNumber -------------------------------------------------------------------------------------------------------

local inputs = {
  "", " ", "0", "  12  ", "1e1", "0x10", "-0x10", "+0x10", "0x1p4", "0X1P-2", "0x1.8", "0x.8", "0x1.", "0x", "0xg",
  "0x10p", "0x1p", "0x1p+", "12\0", "12\0x", "\0", "1 2", "1e", "1e+", "1e-", "1.", ".5", ".", "-.5", "+.5e1", "- 1",
  "--1", "+-1", "inf", "-inf", "+inf", "INF", "Infinity", "-INFINITY", "infinit", "infinityx", "in", "nan", "-nan",
  "NaN", "nan(12)", "nan(abc_1)", "nan()", "nan(", "nan(1 2)", "nanq", "1e500", "-1e500", "1e-400", "4.9e-324",
  "2.4703282292062328e-324", "2.4703282292062329e-324", "0x1.fffffffffffff8p1023", "0x1.fffffffffffff7p1023",
  "0x8000000000000001", "0xffffffffffffffffffff", "1_", "0b1", " \t\n\v\f\r1 \t\n\v\f\r", "\t0x1A\n", "1\0 2",
  "0x 1", "1e5 ", " 1e5", "00012", "1e0001", "123456789012345678901234567890", "0.1", "0.30000000000000004",
  "9007199254740993", "1e22", "1e23", "8.98846567431158e307", "0x1P1024", "0x0.0000000000001P-1022",
  "\194\160" .. "1", "1\194\160", "１",
}

local alphabet = "0123456789.eExXpPabcdfABCDF+- \t\n\0in"
for _ = 1, 6000 do
  local n = math.random(1, 9)
  local s = {}
  for i = 1, n do
    local c = math.random(1, #alphabet)
    s[i] = alphabet:sub(c, c)
  end
  inputs[#inputs + 1] = table.concat(s)
end

for _ = 1, 2000 do
  local x = math.ldexp(math.random(), math.random(-1074, 1023))
  inputs[#inputs + 1] = string.format("%.17g", x)
  inputs[#inputs + 1] = string.format("  %.20e ", -x)
  inputs[#inputs + 1] = string.format("0x%x", math.random(0, 2^31 - 1))
end

local function hex(s)
  if s == "" then return "-" end
  return (s:gsub(".", function(c) return string.format("%02x", c:byte()) end))
end

f = assert(io.open(out .. "/ToNumber.txt", "w"))
for _, s in ipairs(inputs) do
  local n = tonumber(s)
  local result
  if n == nil then
    result = "nil"
  elseif n ~= n then
    result = "nan"
  else
    result = string.format("%.17g", n)
  end
  f:write(hex(s), "\t", result, "\n")
end
f:close()
print(string.format("recorded %d formatted numbers and %d conversions", #values, #inputs))
