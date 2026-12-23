-- needs: os
-- tz: UTC
-- os.date in UTC (add-host-libraries task 4.1): every byte after '%' as loslib 5.1.5 hands it to glibc's strftime,
-- one pair at a time (so flags and widths are bad conversions, printed as they are), '!', '*t', the default format,
-- years from far before year 1 to the end of tm_year, ISO weeks, a zero byte in the format, and argument errors.
-- Every time is explicit: the current time differs between PUC-Rio and looah's host clock.
-- Results are quoted by quote(), as 5.1's %q writes them, not by %q, whose escapes LuaJIT changes (add-luajit-extensions
-- 1.3).
local function show(...)
  local t = {}
  for i = 1, select("#", ...) do t[#t + 1] = tostring((select(i, ...))) end
  print(table.concat(t, " "))
end
local escapes = { ['"'] = '\\"', ["\\"] = "\\\\", ["\n"] = "\\\n", ["\r"] = "\\r", ["\0"] = "\\000" }
local function quote(s) return '"' .. s:gsub('[%z"\\\n\r]', escapes) .. '"' end

local t = 1772993109 -- 2026-03-08 18:05:09 UTC, a Sunday
for c = 1, 255 do
  if c ~= 0 then
    local ch = string.char(c)
    print(string.format("%3d %s %s", c, quote(os.date("%" .. ch, t)), quote(os.date("!%" .. ch, t))))
  end
end

-- Whole formats.
show(os.date(nil, 0))
show(os.date("%c", 0))
show(os.date("!%c|%x|%X|%D|%F|%T|%R|%r", 951782400))
show(os.date("%Y-%m-%d %H:%M:%S", 2^31 - 1), os.date("%Y-%m-%d %H:%M:%S", 2^31), os.date("%c", -2^31))
show(os.date("%-d %_d %0e %^a %#b %10Y %Ez %Oy %E %O %+ %%%", t))
show(os.date("plain text, no conversions", t), os.date("", t), os.date("!", t), os.date("x%", t), os.date("%", t))
show(os.date("%Z %z", t), os.date("!%Z %z", t), os.date("%s", t), os.date("!%s", t))
show(#os.date(("%c"):rep(100), t), #os.date(("%n"):rep(1000), t))

-- A zero byte ends the format, as in C.
show(os.date("%Y\0%m", t), #os.date("%\0x", t), os.date("!*t\0junk", t).year, type(os.date("*t\0", t)))

-- Hours of the day: %I, %l, %p and %P at the edges.
for _, h in ipairs{0, 1, 11, 12, 13, 23} do
  show(h, os.date("!%H %I %k %l %p %P %r", h * 3600))
end

-- Week numbers and ISO years across year ends, for each weekday that a year can start on.
for y = 2020, 2028 do
  for _, md in ipairs{{1, 1}, {1, 2}, {1, 3}, {1, 4}, {1, 7}, {12, 28}, {12, 29}, {12, 30}, {12, 31}} do
    local s = os.time{year = y, month = md[1], day = md[2], hour = 0}
    show(os.date("!%Y-%m-%d %a %j %U %W %V %G %g %u %w", s))
  end
end

-- Years far from 1970: unpadded %Y, %C and %G; %y and %g always two digits; negative years.
for _, y in ipairs{-12345, -1000, -101, -100, -99, -10, -1, 0, 1, 9, 10, 99, 100, 101, 999, 1000, 1582, 1752, 9999,
                   10000, 12345, 123456, 2147483647} do
  local s = os.time{year = y, month = 1, day = 3, hour = 0}
  show(y, s, os.date("!%Y|%C|%y|%G|%g|%F|%D|%c|%V|%U|%W|%j|%s", s))
end

-- The ends of tm_year: past tm_year + 1900's int range glibc prints the year wrapped.
show(os.date("!%Y %C %y %G %g %F %c", 67768036191676799))
show(os.date("!%Y %C %y %G %g %F %c", 67767976233532800))
show(os.date("!%Y %C %y %G %g %F %c", 67767976233532799 - 86400 * 400))
show(os.date("!%Y %C %y %G %g %F %c", -67768040609740800))
show(os.date("!%Y", 67768036191676800), os.date("!%Y", -67768040609740801), os.date("*t", 2^62))
show(os.date("%Y", 1e20), os.date("%Y", -1e20), os.date("%Y", 0/0), os.date("%Y", 1/0))

-- *t, with and without '!'.
for _, s in ipairs{0, -1, 951782400, 1772993109, -62135596800, 67768036191676799} do
  for _, f in ipairs{"*t", "!*t"} do
    local d = os.date(f, s)
    show(s, f, d.year, d.month, d.day, d.hour, d.min, d.sec, d.wday, d.yday, d.isdst)
  end
end
local n = 0
for _ in pairs(os.date("*t", 0)) do n = n + 1 end
show(n)

-- Times are truncated to whole seconds, toward zero.
show(os.date("!%H:%M:%S", 59.9), os.date("!%H:%M:%S", -0.5), os.date("!%H:%M:%S", -1.5), os.date("!%S", "61"))

-- Argument errors.
show(pcall(os.date, {}))
show(pcall(os.date, "%Y", "x"))
show(pcall(os.date, {}, "x"))
show(pcall(os.date, "%Y", {}))
show(os.date(5, 0), os.date(12.5, 0))
