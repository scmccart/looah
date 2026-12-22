-- LuaJIT's numerals: hexadecimal fractions and binary exponents, and binary literals 0b..., in source and in
-- tonumber, which share LuaJIT's number scanner (add-luajit-extensions D3, open question 2).
local function show(x) return string.format("%.17g", x) end

print(show(0x1.8p-3), show(0x.8), show(0x1P2), show(0x1p+4), show(0x1.), show(0xA.8P0), show(0x1.8))
print(show(0x0.1p4), show(0x1p-1074), show(0x1p-1075), show(0x1p1024), show(0x1.fffffffffffff8p0))
print(show(0x1e+1), show(0x1.8e+1), show(0x10-1), show(1e5), show(1e+5), show(.5e-1), show(5-3))
print(0b101, 0B11, 0b0, 0b00000000000000000000000000000000000000000000000000000000000000000000001)
print(show(0b1111111111111111111111111111111111111111111111111111111111111111))
print(show(0b100000000000000000000000000000000000000000000000000001), show(0b1000000000000000000000000000000000000000000000000000011))
print(show(0b10000000000000000000000000000000000000000000000000000101), show(0b11111111111111111111111111111111111111111111111111111))
print(-0b101, 0b11 + 0x1p1, 2^0b11)

local strings = {
  "0b101", "0B11", " 0b11 ", "-0b11", "+0b11", "\t0b1\n", "0b", "0b2", "0b1.1", "0b1p2", "0b1e1",
  "0b11 x", "00b1", "0b1_0", "0x1p4", "0x.8", "0X1P-2", "0x1.8p1", "0x1e+1", "0x", "0x.",
}
for _, s in ipairs(strings) do
  local n = tonumber(s)
  print("[" .. s:gsub("%c", function(c) return "\\" .. c:byte() end) .. "]", n and show(n) or "nil")
end
print(tonumber("0b101", 10), "0b11" + 1, "0x1p4" * 1)

local bad = {
  "0x.", "0x", "0x.p1", "0x1p", "0x1p+", "0b", "0b2", "0b1.1", "0b1p2", "0b1e1", "1e+e+1", "00b1", "1.5e3.2.1",
  "0b10000000000000000000000000000000000000000000000000000000000000000", "3x", "0xg", "1e", "3..2", "0x1p-",
  "1é", "0x1.8.8",
}
for _, src in ipairs(bad) do
  print(src, loadstring("return " .. src, "=num"))
end
