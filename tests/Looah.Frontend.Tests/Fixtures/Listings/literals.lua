-- Literals: numbers, strings, escapes.
local n = {0, -0, 0.1, 1e10, 1e100, 1e-300, 0xff, 0XAB, 0xffffffffffffffffff, 3.14159265358979, 123456789012345678,
  .5, 5., 1E+2, 2.5e-3, 1e308, 1e309, 0x1p4, 2^53, 9007199254740993}
local s = {"", "a", 'b', "\a\b\f\n\r\t\v\\\"\'", "\65\066\0067\0", "\q", "é", "\255", [[]], [[
x]], [==[a]]b]=]c]==], "a\
b"}
local x = 0, -0
local y = 0
