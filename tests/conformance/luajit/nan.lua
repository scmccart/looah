-- "tostring() etc. canonicalize NaN and ±Inf" (LuaJIT 2.1's extensions page; phase 1's D-076 candidate 4): every NaN
-- is "nan", whatever its sign bit, and the infinities "inf" and "-inf", in tostring, print, concatenation,
-- table.concat and string.format, where glibc gives PUC-Rio "-nan" and "+nan".
local nan, inf = 0/0, 1/0
local values = { nan, -nan, -(0/0), inf, -inf, math.huge, -math.huge, tonumber("nan"), tonumber("-nan"), tonumber("inf"),
  tonumber("-inf"), math.sqrt(-1), inf - inf, inf * 0, math.fmod(1, 0) }
for _, v in ipairs(values) do
  print(v, tostring(v), v .. "", table.concat({ v, v }, ","), string.format("%s|%d", tostring(v), 1))
end

for _, v in ipairs { nan, -nan, inf, -inf } do
  print(string.format("[%f] [%+f] [% f] [%5f] [%-6f|] [%05f] [%+e] [%G] [%+g] [% E] [%.3g] [%10.2f] [%-+8g|] [%+ f] [%+010.2f]",
    v, v, v, v, v, v, v, v, v, v, v, v, v, v, v))
end
