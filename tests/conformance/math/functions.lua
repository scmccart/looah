-- needs: math
-- Every function of manual section 5.6, and 5.1.5's math.mod: ordinary values, signed zeros (shown as 1/x),
-- infinities, NaN and argument errors. No random numbers are printed: their sequence is LuaJIT's, not PUC-Rio's.
-- glibc prints a NaN with its sign set as "-nan" and looah prints every NaN as "nan" (D-049), so NaN is shown as NaN.
local inf, nz = math.huge, -1 / math.huge
local function show(...)
  local t = { ... }
  for i = 1, select("#", ...) do
    local x = t[i]
    if x ~= x then
      t[i] = "NaN"
    elseif x == 0 and type(x) == "number" then
      t[i] = 1 / x > 0 and "+0" or "-0"
    end
  end
  return unpack(t, 1, select("#", ...))
end

print(math.pi, math.huge, -math.huge, math.pi == 3.141592653589793)
print(type(math.mod), math.mod == math.fmod)

print("abs", show(math.abs(-3), math.abs(3.5), math.abs(nz), math.abs(-inf), math.abs(0 / 0)))
print("ceil", show(math.ceil(-0.5), math.ceil(0.5), math.ceil(-1), math.ceil(2 ^ 60 + 0.5), math.ceil(inf), math.ceil(nz), math.ceil(1e-300)))
print("floor", show(math.floor(-0.5), math.floor(0.5), math.floor(3.7), math.floor(-3.2), math.floor(-inf), math.floor(nz), math.floor(-1e-300)))
print("sqrt", show(math.sqrt(16), math.sqrt(2), math.sqrt(nz), math.sqrt(inf), math.sqrt(-1)))
print("pow", show(math.pow(2, 10), math.pow(2, 0.5), math.pow(-8, 1 / 3), math.pow(0, -1), math.pow(nz, -1), math.pow(nz, -2)))
print("pow", show(math.pow(1, 0 / 0), math.pow(0 / 0, 0), math.pow(-1, inf), math.pow(2, -inf), math.pow(-inf, 3), math.pow(-inf, -3)))
print("exp", show(math.exp(0), math.exp(1), math.exp(-1), math.exp(710), math.exp(-inf), math.exp(-746)))
print("log", show(math.log(1), math.log(math.exp(2)), math.log(0), math.log(nz), math.log(inf), math.log(-1)))
print("log10", show(math.log10(1000), math.log10(2), math.log10(0), math.log10(inf), math.log10(1e-300)))
print("sin", show(math.sin(0), math.sin(nz), math.sin(math.pi / 6), math.sin(1), math.sin(inf)))
print("cos", show(math.cos(0), math.cos(math.pi), math.cos(1), math.cos(-inf)))
print("tan", show(math.tan(0), math.tan(nz), math.tan(1), math.tan(math.pi / 4)))
print("asin", show(math.asin(0), math.asin(nz), math.asin(1), math.asin(0.5), math.asin(2)))
print("acos", show(math.acos(1), math.acos(0), math.acos(-1), math.acos(0.5), math.acos(-2)))
print("atan", show(math.atan(0), math.atan(nz), math.atan(1), math.atan(inf), math.atan(-inf)))
print("atan2", show(math.atan2(1, 1), math.atan2(0, -1), math.atan2(nz, -1), math.atan2(nz, 1), math.atan2(0, nz), math.atan2(nz, nz)))
print("atan2", show(math.atan2(1, 0), math.atan2(-1, 0), math.atan2(inf, inf), math.atan2(-inf, -inf), math.atan2(1, -inf), math.atan2(-1, inf)))
print("sinh", show(math.sinh(0), math.sinh(nz), math.sinh(1), math.sinh(-1), math.sinh(1000), math.sinh(-inf)))
print("cosh", show(math.cosh(0), math.cosh(1), math.cosh(-1), math.cosh(1000), math.cosh(-inf)))
print("tanh", show(math.tanh(0), math.tanh(nz), math.tanh(0.5), math.tanh(100), math.tanh(-inf)))
print("deg", show(math.deg(math.pi), math.deg(1), math.deg(nz), math.deg(inf)))
print("rad", show(math.rad(180), math.rad(1), math.rad(nz), math.rad(-inf)))

print("fmod", show(math.fmod(7, 3), math.fmod(-7, 3), math.fmod(7, -3), math.fmod(-7, -3), math.fmod(5.5, 2), math.fmod(-6, 3)))
print("fmod", show(math.fmod(6, -3), math.fmod(nz, 1), math.fmod(1, inf), math.fmod(-1, inf), math.fmod(1, 0), math.fmod(inf, 1)))
print("fmod", show(math.fmod(1e300, 3), math.fmod(2 ^ 53 + 2, 3), math.fmod(0.3, 0.1)))
print("mod", show(math.mod(-7, 3), math.mod(7.5, 2)))

print("frexp", show(math.frexp(8)))
print("frexp", show(math.frexp(-3)))
print("frexp", show(math.frexp(0.1)))
print("frexp", show(math.frexp(0)))
print("frexp", show(math.frexp(nz)))
print("frexp", show(math.frexp(inf)))
print("frexp", show(math.frexp(-inf)))
print("frexp", show(math.frexp(0 / 0)))
print("frexp", show(math.frexp(5e-324)))
print("frexp", show(math.frexp(-2.2250738585072014e-308)))
print("frexp", show(math.frexp(1e-310)))
print("frexp", show(math.frexp(1.7976931348623157e308)))

print("ldexp", show(math.ldexp(0.5, 4), math.ldexp(1, -1074), math.ldexp(1, -1075), math.ldexp(1, 1024), math.ldexp(-1, 1024)))
print("ldexp", show(math.ldexp(nz, 10), math.ldexp(3, 0), math.ldexp(0.75, 2.9), math.ldexp(1, -2.5), math.ldexp(1, "3")))
print("ldexp", show(math.ldexp(1.5, -1074), math.ldexp(2.5, -1074), math.ldexp(1e-310, 100), math.ldexp(inf, -5000)))

print("modf", show(math.modf(3.7)))
print("modf", show(math.modf(-3.7)))
print("modf", show(math.modf(-0.5)))
print("modf", show(math.modf(5)))
print("modf", show(math.modf(-5)))
print("modf", show(math.modf(nz)))
print("modf", show(math.modf(inf)))
print("modf", show(math.modf(-inf)))
print("modf", show(math.modf(0 / 0)))
print("modf", show(math.modf(2 ^ 52 + 0.5)))
print("modf", show(math.modf(-2 ^ 60)))
print("modf", show(math.modf(1e-310)))

print("max", show(math.max(1), math.max(3, 1, 2), math.max(-1, -5), math.max(1, inf), math.max(nz, 0), math.max(0, nz)))
print("max", show(math.max(0 / 0, 1), math.max(1, 0 / 0), math.max("10", 9)))
print("min", show(math.min(1), math.min(3, 1, 2), math.min(-1, -5), math.min(1, -inf), math.min(nz, 0), math.min(0, nz)))
print("min", show(math.min(0 / 0, 1), math.min(1, 0 / 0), math.min("10", 9)))

-- Numeric strings convert, as luaL_checknumber converts them.
print("strings", math.floor("3.7"), math.abs("-2"), math.sqrt(" 0x10 "), math.max("1e2", "5"))

-- Argument errors.
local function err(f, ...)
  local ok, message = pcall(f, ...)
  print(ok, message)
end
err(math.max)
err(math.min)
err(math.floor)
err(math.abs, "x")
err(math.sin, {})
err(math.atan2, 1)
err(math.pow, 2)
err(math.fmod, 1, nil)
err(math.mod, true)
err(math.ldexp, 1)
err(math.frexp, nil)
err(math.modf)
err(math.max, 1, 2, "x")
err(math.min, 1, nil)
err(math.log, "1e")
err(math.random, 1, 2, 3)
err(math.random, 0)
err(math.random, 3, 1)
err(math.random, "x")
err(math.random, 1, {})
err(math.random, "x", {})
err(math.randomseed)
err(math.randomseed, "seed")
-- Both arguments bad: 5.1.5 built by gcc checks the second of atan2, fmod, ldexp and pow first.
err(math.atan2, "x")
err(math.atan2, "x", {})
err(math.fmod, {}, "y")
err(math.mod, true)
err(math.pow, "x")
err(math.ldexp, "x")
err(math.ldexp, "x", "y")
-- Called from Lua, the errors carry the caller's position.
err(function() return math.random(1, 2, 3) end)
err(function() return math.random(-1) end)
err(function() return math.floor() end)
err(function() math.randomseed() end)
err(function() return math.mod(true) end)
err(function() return math.atan2(1, "y") end)

-- random's ranges, without printing what it drew.
math.randomseed(12)
local ok = true
for _ = 1, 1000 do
  local r = math.random()
  local a, b, c = math.random(10), math.random(-3, 3), math.random(5, 5)
  ok = ok and r >= 0 and r < 1 and a >= 1 and a <= 10 and a == math.floor(a)
    and b >= -3 and b <= 3 and b == math.floor(b) and c == 5
end
print("ranges", ok, math.random(1.9), math.random(2.5, 2.9), math.randomseed(1))
math.randomseed(7)
local x, y = math.random(), math.random(100)
math.randomseed(7)
print("reseed", x == math.random(), y == math.random(100))
math.randomseed("7")
print("string seed", x == math.random())
