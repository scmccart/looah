-- LuaJIT 3's bit operators (add-luajit-3-syntax D10): their results at the boundaries of the 32-bit conversion, folded
-- and computed, and what they refuse.
local values = {
  "0", "1", "-1", "0.5", "1.5", "2.5", "-0.5", "-1.5", "-2.5", "0.49999999999999994", "3.7", "-3.7",
  "2147483647", "2147483648", "2147483649", "-2147483648", "-2147483649", "4294967295", "4294967296", "4294967297",
  "-4294967296", "-4294967297", "1099511627781", "-1099511627781", "2251799813685251", "4503599627370499",
  "9007199254740994", "1152921504606851072", "-1152921504606846976", "1e300", "0xffffffff", "0x7fffffff", "0x80000000",
}

for _, v in ipairs(values) do
  local results = { v }
  for _, form in ipairs { "~V", "V | 0", "V & 0xff00ff00", "V ~ -1", "V << 3", "V >> 3", "V ~>> 3", "1 << V", "-256 >> V", "-256 ~>> V" } do
    local folded = assert(loadstring("return " .. form:gsub("V", function() return "(" .. v .. ")" end)))()
    local computed = assert(loadstring("local v = " .. v .. " return " .. form:gsub("V", "v")))()
    assert(folded == computed, v .. " in " .. form)
    results[#results + 1] = string.format("%d", computed)
  end
  print(table.concat(results, " "))
end

-- Values that no number literal writes.
local inf, nan = 1/0, 0/0
print(inf | 0, -inf | 0, nan | 0, ~inf, ~nan, inf & -1, nan ~ 5, 1 << inf, 1 << nan)

-- Shift counts use their low five bits.
for _, n in ipairs { 0, 1, 31, 32, 33, 63, 64, -1, -31, -32, 2^32 + 3 } do
  print(n, 1 << n, 0x80000001 << n, -1 >> n, 0x80000000 >> n, -256 ~>> n, 0x7fffffff ~>> n)
end

-- The operators don't use the library, or the environment.
local library = bit
bit = nil
print(5 & 4, 5 | 2, 5 ~ 1, ~5, 5 << 1, 5 >> 1, -5 ~>> 1)
bit = library

-- Operands must be numbers: no strings, no metamethods. The first one that isn't is named.
local function try(f, ...)
  print(select(2, pcall(f, ...)))
end
local mt = {}
for _, event in ipairs { "band", "bor", "bxor", "shl", "shr", "sar", "bnot", "lt", "add", "unm" } do
  mt["__" .. event] = function() return "called" end
end
local object = setmetatable({}, mt)
try(function() return "3" | 0 end)
try(function() local a, b = "x", {} return a & b end)
try(function() local a, b = 1, {} return a & b end)
try(function() local a, b = {}, 1 return a ~ b end)
try(function() local a, b = nil, true return a << b end)
try(function() local a, b = 1, "2" return a >> b end)
try(function() local a = {} return a.b ~>> 1 end)
try(function() local a = {} return 1 | a.b end)
try(function() return ~undefined end)
try(function() local a = "1" return ~a end)
try(function() return object & 1 end)
try(function() return 1 | object end)
try(function() return object ~ object end)
try(function() return ~object end)
try(function() return 1 .. 2 << 1 end)
try(function() local t = {} return ~t["x"] end)
print(bit.bor("3", 0))

-- In every position an expression can be.
local t = { 6, k = 12, f = function(...) return ... end }
print(t[1] & 3, t.k | t[1], t.f(9) & 1, #"abc" << 2, (3 | 4) * 2, t[1 | 0], -(1 << 4), ~t[1] & 0xf)
if 6 & 1 == 0 then print "even" end
while t[1] & 4 != 0 do t[1] = t[1] << 1 end
print(t[1])
for i = 1 << 2, 1 << 3, 1 << 1 do io.write(i, " ") end
print()
local r = 0
for i = 0, 31 do
  r = r | ((i & 1) << i)
end
print(r, r >> 1, r ~>> 1, r ~ (r << 1))
