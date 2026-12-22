-- string.format's conversions that LuaJIT 2.1 extends, moved from string/format.lua (add-luajit-extensions 1.3), and
-- extended by task 3.4: %q of control characters and other bytes, which reads back; %s and %q of non-strings, through
-- __tostring; %a and %A.
local function show(...)
  local ok, r = pcall(string.format, ...)
  print(ok, r)
end
local named = setmetatable({}, { __tostring = function() return "named" end })

show("%q", "a\r\0b\n")
show("%q", "quote \" backslash \\ tab \t bell \a byte \200 end")
show("%s", named)
show("%s", nil)
show("%s", true)
show("%q", nil)
show("%q", named)
show("%a", 1)
show("%10.3a", 1)

-- %q: a control character takes three digits only before a digit.
show("%q", "\0001\0a\0019\1\127\1279\31x\0310\r\n")
show("%q", 1 / 3)
show("%q", 10)
show("%q", true)
show("%5q", "width ignored")
local t = {}
for i = 0, 255 do t[#t + 1] = string.format("%q", string.char(i)) end
print(table.concat(t, " "))

-- Every one-byte string, and every pair with a digit after it, reads back.
local bad = 0
for i = 0, 255 do
  for _, s in ipairs({ string.char(i), string.char(i) .. "7", "7" .. string.char(i) }) do
    if loadstring("return " .. string.format("%q", s))() ~= s then bad = bad + 1 end
  end
end
print("round trip failures", bad)

-- %s: __tostring's result, padded and cut; whatever it returns is shown as tostring shows it.
show("[%5s|%-5s|%.2s]", named, true, nil)
show("%s", setmetatable({}, { __tostring = function() return 42 end }))
show("%s", setmetatable({}, { __tostring = function() return "a", "b" end }))
show("%s", setmetatable({}, { __tostring = function(...) return select("#", ...) end }))
show("%s", setmetatable({}, { __tostring = function() return nil end }))
show("%s", setmetatable({}, { __tostring = function() return false end }))
show("%s", setmetatable({}, { __tostring = function() error("from __tostring", 0) end }))
show("%s %s", 1.5, 1e100)
show("%s and %q", named, named)
show("%s", setmetatable({}, { __tostring = function() return string.format("%s!", named) end }))

-- %a and %A.
local zero = 0
-- -0 is computed: PUC-Rio 5.1 (and looah) merge the constants 0 and -0 in one function.
local values = { 0, -zero, 1, -1, 0.5, 1.5, 0.1, 1 / 3, 255, 1e300, 2^1023 * 1.999999, 2^-1022, 2^-1074, 3 * 2^-1074,
  1.03125, 1.96875, 1.0625, 1.09375, 2^-1074 * 255, 1 / 0, -1 / 0, 0 / 0, -(0 / 0) }
for _, f in ipairs({ "%a", "%A", "%.0a", "%.1a", "%.2a", "%.3a", "%.12a", "%.13a", "%.20a", "%#a", "%#.0a", "%+a",
  "% a", "%25a", "%-25a|", "%025a", "%+025.2A", "%#.0A", "%- 12.1a|" }) do
  local out = {}
  for _, v in ipairs(values) do out[#out + 1] = string.format(f, v) end
  print(f, table.concat(out, " "))
end
show("%a", "0x10")
show("%a", "x")
