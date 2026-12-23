-- needs: os
-- tz: America/New_York
-- os.date in New York (add-host-libraries task 4.1): local time, %Z, %z, %s and *t's isdst on each side of the 2026
-- transitions, '!' beside local time, and %s, which glibc computes with mktime from the fields, so "!%s" reads UTC
-- fields as New York standard time. Dates before 1883-11-18, when New York kept local mean time, are left out: .NET's
-- TimeZoneInfo rounds that offset (-4:56:02) to whole minutes, and has no "LMT" name. Results are quoted by quote(), as
-- 5.1's %q writes them, not by %q, whose escapes LuaJIT changes (add-luajit-extensions 1.3).
local function show(...)
  local t = {}
  for i = 1, select("#", ...) do t[#t + 1] = tostring((select(i, ...))) end
  print(table.concat(t, " "))
end
local escapes = { ['"'] = '\\"', ["\\"] = "\\\\", ["\n"] = "\\\n", ["\r"] = "\\r", ["\0"] = "\\000" }
local function quote(s) return '"' .. s:gsub('[%z"\\\n\r]', escapes) .. '"' end

-- Around 2026-03-08 07:00 UTC (02:00 EST becomes 03:00 EDT) and 2026-11-01 06:00 UTC (02:00 EDT becomes 01:00 EST).
for _, base in ipairs{1772953200, 1793512800} do
  for _, delta in ipairs{-86400, -3601, -3600, -1, 0, 1, 1799, 3599, 3600, 86400} do
    local s = base + delta
    local d = os.date("*t", s)
    show(s, os.date("%c|%Z|%z|%s|%j|%U|%W|%V|%u", s), os.date("!%c|%Z|%z|%s", s), d.hour, d.min, d.isdst, d.yday)
  end
end

-- The default format, a day each season, midnights and noons.
for _, s in ipairs{0, 951782400, 1767225600, 1772993109, 1782000000, 1798761599, 1798761600} do
  show(s, os.date(nil, s), os.date("%x %X %p %Z", s), os.date("%H %I %l %k %P", s))
end

-- Every byte after '%' once in daylight time and once in standard time.
for _, s in ipairs{1782000000, 1767225600} do
  local t = {}
  for c = 32, 126 do t[#t + 1] = os.date("%" .. string.char(c), s) end
  print(quote(table.concat(t, "|")))
end

-- Years past 2037 follow the zone's last rule. Summers before 2007 are left out: Windows' zone data has no US history
-- before its current rules.
for _, s in ipairs{2147483647, 2147483648, 4102444800, 4118000000, 32503680000, 253402300799, 253418000000, -86400} do
  show(s, os.date("%Y-%m-%d %H:%M:%S %Z %z", s), os.date("*t", s).isdst)
end
