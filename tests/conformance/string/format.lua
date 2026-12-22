-- string.format: every conversion, flag, width and precision class, and every error message (add-string-library
-- tasks 4.1 and 4.2). Results are quoted so that spaces and zero bytes are visible, by quote(), as 5.1's %q writes
-- them, not by %q, whose escapes LuaJIT changes. The conversions LuaJIT extends (%q of control characters, %s and %q of
-- non-strings, %a) are in luajit/string/format.lua instead (add-luajit-extensions 1.3).
local escapes = { ['"'] = '\\"', ["\\"] = "\\\\", ["\n"] = "\\\n", ["\r"] = "\\r", ["\0"] = "\\000" }
local function quote(s) return '"' .. s:gsub('[%z"\\\n\r]', escapes) .. '"' end
local function show(...)
  local ok, r = pcall(string.format, ...)
  if ok then print(quote(r)) else print("error", r) end
end
local function try(f) print(pcall(f)) end

-- Literals and %%.
show("")
show("plain text")
show("100%% sure, %%%%")
show("a\0b%dc\0", 5)

-- %d and %i: truncation toward zero, C's cast for anything beyond a long.
for _, x in ipairs { 0, 1, -1, 3.7, -3.7, 2^31, -2^31, 2^53, 2^62, 2^63, -2^63, 1e20, -1e20, 1/0, -1/0, 0/0 } do
  show("%d|%i", x, x)
end
show("%d %d %d", "10", " 0x10 ", "1e2")
show("[%5d][%-5d][%05d][%+d][% d][%+ d][%.3d][%8.3d][%-8.3d][%08.3d]", 42, 42, 42, 42, 42, 42, 42, 42, 42, 42)
show("[%5d][%-5d][%05d][%+d][% d][%.3d][%08.3d]", -42, -42, -42, -42, -42, -42, -42)
show("[%.0d][%.d][%5.0d][%+.0d][% .0d][%#d]", 0, 0, 0, 0, 0, 7)
show("[%99d]", 1)
show("[%-99.99d]", -1)

-- %o, %u, %x and %X: through long to unsigned, as on x86-64.
for _, x in ipairs { 0, 1, 255, -1, -255, 2^32, 2^63, 2^63 + 2^11, 2^64, 1e20, -2^63, -1e20, 1/0, -1/0, 0/0 } do
  show("%o|%u|%x|%X", x, x, x, x)
end
show("[%#o][%#o][%#.0o][%#5o][%#x][%#X][%#x][%#08x][%-#8x][%#.4x]", 8, 0, 0, 8, 255, 255, 0, 255, 255, 1)
show("[%+u][% x][%05u][%.0x][%.5o]", 5, 5, 5, 0, 8)

-- %c: the low byte of an int; a zero byte ends the conversion.
show("%c%c%c", 72, 105, 33)
show("[%c][%5c][%-5c][%05c]", 65, 65, 65, 65)
show("[%c][%5c][%-5c]", 0, 0, 0)
show("[%c][%c][%c][%c]", 256 + 65, -191, 65.9, 2^40)
show("%c", "65")

-- %s: precision, width, zero bytes, and strings of 100 bytes or more.
show("[%s][%10s][%-10s][%.2s][%5.1s][%.0s][%.s][%5.s][%010s]", "abc", "abc", "abc", "abc", "abc", "abc", "abc", "abc", "abc")
show("[%s][%s]", 12, 1.5)
show("[%s][%5s][%.5s]", "a\0b", "a\0b", "\0ab")
print(#("%s"):format(("x"):rep(99) .. "\0"), #("%s"):format(("x"):rep(100) .. "\0"), #("%s"):format(("x"):rep(102)))
print(#("%5s"):format(("x"):rep(150) .. "\0y"), #("%.99s"):format(("x"):rep(150)), #("%.20s"):format(("x"):rep(150) .. "\0"))
print(#("%-99s|"):format("x"), ("%.3s"):format(("abc"):rep(50)))

-- %q.
show("%q", "plain")
show("%q", "quote \" backslash \\ and a new\nline")
show("%q", 42)
show("[%10q][%-q][%.1q]", "a", "b", "cd")

-- %f, %e and %g.
local values = { 0, 1, -1, 0.5, 1.5, 2.5, -2.5, 0.1, 1/3, -2/3, 100, 123456789, 1e15 + 0.5, 0.000123456, 1e-5, 1e-10,
  123.456, 9.9999, 99999.5, 999999.5, 1e100, 1e300, 2^-1074, 2^-1022, 1.7976931348623157e308, 2^53, 1e21, 1e22, 1e23 }
for _, x in ipairs(values) do
  show("%f|%e|%E|%g|%G", x, x, x, x, x)
  show("%.0f|%.0e|%.0g|%.1f|%.1e|%.1g|%.3f|%.3e|%.3g|%.14g|%.17g", x, x, x, x, x, x, x, x, x, x, x)
  show("%#.0f|%#.0e|%#g|%#.3g|%#.0g|%#.10g", x, x, x, x, x, x)
end
show("%.20f|%.30e|%.40g", 0.1, 0.1, 0.1)
show("%.99f", 1/3)
show("%.99e", 2^-1074)
show("%.99g", 1e-300)
show("%99.99f", 1.7976931348623157e308)
show("[%10.3f][%-10.3f][%010.3f][%+.3f][% .3f][%+010.2f][%-+10.2f][% 010.2f]", 3.14159, 3.14159, 3.14159, 3.14159, 3.14159, 3.14159, 3.14159, 3.14159)
show("[%10.3f][%-10.3f][%010.3f][%+.3f][% .3f][%+010.2f]", -3.14159, -3.14159, -3.14159, -3.14159, -3.14159, -3.14159)
show("[%12.3e][%-12.3E][%012.3e][%+e][% e]", 12345.678, 12345.678, -12345.678, 12345.678, 12345.678)
show("[%12g][%-12G][%012g][%+g][% g][%012.3g]", 1e-5, 1e-5, -1e-5, 1e-5, 1e-5, 123456)
show("%.3f %.2f %.1f %.0f %.0f", 1.0005, 1.005, 0.25, -0.5, 0.5000000000000001)
show("%.0e %.0e %.0e %.1e %.0g %.0g", 25, 35, 9.5, 9.95, 25, 950)
show("%.14g %.14g %.14g", 100000000000005, 100000000000015, 99999999999999.5)
show("%g %g %g %g %g %g", 100000, 1e6, 0.0001, 0.00001, 123456.5, 1234567)
local zero = 0
show("%f|%e|%g|%+f|% g", -zero, -zero, -zero, -zero, -zero)
show("%5.1f|%5.1e", 9.96, 9.96)
-- glibc's "#" with %g when rounding carries P integer digits to 10^P: no fraction digits.
for _, x in ipairs { 999999.5, 9999995, 999.5, 9995, 99.96, 0.0009999995, 99999.95, 9.96, 0.9996, 9999.5, -9999.7, 99995 } do
  show("%#g|%#.3g|%#.2g|%#.1g|%#.4g|%#.5g|%#12.4G|%#.0g|%.4g", x, x, x, x, x, x, x, x, x)
end

-- Infinities and NaN (a NaN with its sign bit clear: glibc prints 0/0 as "-nan", looah every NaN as "nan"). The '+'
-- flag on a NaN, which LuaJIT ignores ("tostring() etc. canonicalize NaN"), is in luajit/nan.lua.
local nan = -(0/0)
for _, x in ipairs { 1/0, -1/0, nan } do
  show("%f|%e|%g|%E|%G|%.3f|%#g", x, x, x, x, x, x, x)
  show("[%10f][%-10e][%010g][% f]", x, x, x, x)
  if x == x then show("[%+f][%+010.2f]", x, x) end
end

-- Several conversions at once.
show("%5.3s|%-5d|%+.3e|%#x|%o|%c%c", "abcdef", 42, 12345.678, 255, 8, 72, 105)
show("%s=%d (%5.2f%%)", "x", 3, 45.678)
show("%d", 1, 2, 3)

-- Errors.
show("%d")
show("%d %d", 1)
show("%s")
show("%")
show("abc%")
show("%5")
show("%-")
show("%5%")
show("%d", "x")
show("%d", {})
show("%x", nil)
show("%c", "a")
show("%f", true)
show("%z", 1)
show("%F", 1)
show("%\0d", 1)
show("%\200", 1)
show("%-----d", 1)
show("%------d", 1)
show("%-+ #0d", 1)
show("%-+ #0-d", 1)
show("%100d", 1)
show("%1.100d", 1)
show("%.123d", 1)
show("%999f", 1)
try(function() return string.format() end)
try(function() return string.format({}) end)
try(function() return ("%d"):format() end)
try(function() return ("%d %s"):format(1) end)
try(function() return ("%d"):format("x") end)
try(function() return ("%y"):format(1) end)
print(string.format(12), string.format(1.5))
