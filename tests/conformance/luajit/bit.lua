-- The bit library (add-luajit-extensions 3.1, design D4): every function, with arguments at the boundaries of the
-- 32-bit conversion (±2^31, ±2^32, non-integers, ties, NaN, infinities, numbers past 2^53, numeric strings).
local values = {
  0, 1, -1, 0.5, 1.5, 2.5, -0.5, -1.5, -2.5, 0.49999999999999994, 3.7, -3.7,
  2^31 - 1, 2^31, 2^31 + 1, -2^31, -2^31 - 1, 2^32 - 1, 2^32, 2^32 + 1, -2^32, -2^32 - 1,
  2^40 + 5, -2^40 - 5, 2^51 + 3, 2^52 + 3, 2^53 + 2, 2^60 + 2^12, -2^60, 1e300,
  1/0, -1/0, 0/0, "12", " 0x10 ", "1e3", "-7.5",
}

for _, v in ipairs(values) do
  print(v, bit.tobit(v), bit.bnot(v), bit.bswap(v), bit.tohex(v))
end

-- The spec's scenarios.
print(bit.tobit(0xffffffff), bit.bnot(0), bit.band(0xff, 0x0f), bit.lshift(1, 33))
print(bit.tohex(255), bit.tohex(255, 2), bit.tohex(255, -4))

-- n-ary operations, with one argument and with many.
print(bit.band(0xff, 0x0f), bit.bor(0xf0, 0x0f), bit.bxor(0xff, 0x0f))
print(bit.band(-1), bit.bor(7), bit.bxor(9))
print(bit.band(0xffffffff, 0xff00ff00, 0x0ff00ff0), bit.bor(1, 2, 4, 8, 16), bit.bxor(1, 3, 7, 15))
print(bit.band(2^32 + 3, 2^31 + 1), bit.bor(-2^31, 1), bit.bxor(0/0, 1/0, 5))
print(bit.band("15", 6), bit.bor("0x10", 1), bit.bxor(1.5, 2.5))

-- Shifts and rotations use the count's low five bits.
for _, n in ipairs { 0, 1, 4, 31, 32, 33, -1, -31, 63, 2^32 + 3, 1.5, 2.5 } do
  print(n, bit.lshift(1, n), bit.lshift(0x80000001, n), bit.rshift(-1, n), bit.rshift(0x80000000, n),
    bit.arshift(-256, n), bit.arshift(0x7fffffff, n), bit.rol(0x12345678, n), bit.ror(0x12345678, n))
end

-- tohex's digit count: default 8, at most 254, upper case for a negative count, none for zero.
for _, n in ipairs { 1, 2, 3, 4, 7, 8, 9, 16, 17, 0, -1, -2, -8, -9, 2^31, -2^31, 2^32 + 2, 1.5, -2.5, "4" } do
  local s = bit.tohex(0x89abcdef, n)
  print(n, #s, #s <= 20 and s or s:sub(-20))
end
print(bit.tohex(0, 0), bit.tohex(0, 1), bit.tohex(-1), bit.tohex(-1, -3), bit.tohex(255, 300):len())

-- Errors: a missing or non-numeric argument. LuaJIT puts the caller's position before a library's argument error, where
-- PUC-Rio puts none; that difference isn't one of its listed extensions, so the position is dropped here.
local function try(f)
  local ok, e = pcall(f)
  print(ok, (string.gsub(e, "^[^:]*:%d+: ", "")))
end
try(function() return (bit.tobit()) end)
try(function() return (bit.tobit("x")) end)
try(function() return (bit.tobit({})) end)
try(function() return (bit.bnot(nil)) end)
try(function() return (bit.band()) end)
try(function() return (bit.bor(1, 2, "y")) end)
try(function() return (bit.bxor(1, nil)) end)
try(function() return (bit.lshift(1)) end)
try(function() return (bit.rshift("z", 1)) end)
try(function() return (bit.rol(1, {})) end)
try(function() return (bit.tohex()) end)
try(function() return (bit.tohex(1, nil)) end)
try(function() return (bit.tohex(1, "q")) end)
try(function() return (bit.bswap(true)) end)

-- The library is a global and the module require returns.
print(type(bit), require("bit") == bit, package.loaded.bit == bit)
local names = {}
for k in pairs(bit) do names[#names + 1] = k end
table.sort(names)
print(table.concat(names, " "))
