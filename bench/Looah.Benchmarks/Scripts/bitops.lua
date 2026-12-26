-- A xorshift generator and a bit count, written with LuaJIT 3's bit operators and with the bit library.
local band, bor, bxor, lshift, rshift = bit.band, bit.bor, bit.bxor, bit.lshift, bit.rshift

function operators()
  local x, count = 2463534242, 0
  for i = 1, 100000 do
    x = x ~ (x << 13)
    x = x ~ (x >> 17)
    x = x ~ (x << 5)
    count = count + (x & 1) + ((x >> 7 | i) & 1)
  end
  return count
end

function library()
  local x, count = 2463534242, 0
  for i = 1, 100000 do
    x = bxor(x, lshift(x, 13))
    x = bxor(x, rshift(x, 17))
    x = bxor(x, lshift(x, 5))
    count = count + band(x, 1) + band(bor(rshift(x, 7), i), 1)
  end
  return count
end

bench = operators   -- what the NativeAOT harness times
