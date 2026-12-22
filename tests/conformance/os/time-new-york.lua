-- needs: os
-- tz: America/New_York
-- os.time across New York's 2026 transitions (add-host-libraries task 4.1): the hour skipped on 8 March and the hour
-- repeated on 1 November, with isdst nil, false and true, as glibc's mktime resolves them. Without isdst, glibc reads a
-- repeated hour with the offset its last mktime call used, so the order of the calls below matters, and is part of
-- what is checked. Each result is shown with its local time and zone.
local function show(...)
  local t = {}
  for i = 1, select("#", ...) do t[#t + 1] = tostring((select(i, ...))) end
  print(table.concat(t, " "))
end
local function T(y, m, d, h, mi, dst)
  local t = os.time{year = y, month = m, day = d, hour = h, min = mi, sec = 0, isdst = dst}
  show(y, m, d, h, mi, dst, t, t and os.date("%Y-%m-%d %H:%M:%S %Z %z", t))
end

-- Before anything sets mktime's offset, a repeated hour reads as daylight time.
T(2026, 11, 1, 1, 30)

for _, dst in ipairs{"nil", "false", "true"} do
  local v
  if dst == "true" then v = true elseif dst == "false" then v = false end
  for _, hm in ipairs{{1, 30}, {1, 59}, {2, 0}, {2, 30}, {2, 59}, {3, 0}, {3, 30}} do
    T(2026, 3, 8, hm[1], hm[2], v)
  end
  for _, hm in ipairs{{0, 30}, {0, 59}, {1, 0}, {1, 30}, {1, 59}, {2, 0}, {2, 30}} do
    T(2026, 11, 1, hm[1], hm[2], v)
  end
end

-- The repeated hour without isdst follows the last call's offset: daylight after a summer time, standard after a
-- winter one, and after a skipped hour the offset that skipping used.
T(2026, 7, 1, 12, 0)
T(2026, 11, 1, 1, 30)
T(2026, 1, 1, 12, 0)
T(2026, 11, 1, 1, 15)
T(2026, 3, 8, 1, 30, true)
T(2026, 11, 1, 1, 45)
T(2026, 3, 8, 2, 30)
T(2026, 11, 1, 1, 10)

-- isdst that isn't the zone's then: the offset of the nearest time that has it.
T(2026, 1, 15, 12, 0, true)
T(2026, 7, 15, 12, 0, false)
T(2026, 12, 31, 23, 0, true)
T(2027, 6, 1, 0, 0, false)

-- Normalised fields that land in or across a transition.
T(2026, 3, 7, 26, 30)
T(2026, 3, 8, 0, 150)
T(2026, 10, 32, 1, 30)
T(2026, 11, 1, 25, 30)

-- Ordinary dates, and past 2037, the zone's last explicit transition. Summers before 2007 are left out: Windows'
-- zone data has no US history before its current rules, so TimeZoneInfo there extends them back.
T(1970, 1, 1, 0, 0)
T(1999, 12, 31, 23, 59)
T(2038, 1, 19, 3, 14)
T(2100, 7, 4, 12, 0)
T(2100, 12, 25, 12, 0)

-- os.date's fields read back through os.time give the same time, in and around both transitions.
for _, t in ipairs{1772949600, 1772953199, 1772953200, 1772956800, 1793509200, 1793512799, 1793512800, 1793516400} do
  local d = os.date("*t", t)
  show(t, os.time(d), d.hour, d.min, d.isdst)
end
