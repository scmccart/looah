-- needs: os
-- tz: UTC
-- os.time, os.difftime, os.clock and os.setlocale in UTC (add-host-libraries task 4.1): mktime's normalisation of
-- every field, isdst in a zone without daylight time, C int wrapping of huge fields, the range of tm_year, missing
-- fields and argument errors. Nothing prints the current time or os.clock's value: PUC-Rio takes them from the system
-- and its CPU time, looah from the host's clock (a divergence by design, D5: os.clock is the clock's elapsed time).
local function show(...)
  local t = {}
  for i = 1, select("#", ...) do t[#t + 1] = tostring((select(i, ...))) end
  print(table.concat(t, " "))
end
local function T(t) show(pcall(os.time, t)) end

-- Fields and their defaults: hour 12, min and sec 0.
T{year = 1970, month = 1, day = 1, hour = 0}
T{year = 1970, month = 1, day = 1}
T{year = 2026, month = 1, day = 1, hour = 0, min = 0, sec = 0}
T{year = 2000, month = 2, day = 29, hour = 23, min = 59, sec = 59}
-- -1 is mktime's failure value, so the second before 1970 is nil.
T{year = 1969, month = 12, day = 31, hour = 23, min = 59, sec = 59}
T{year = 1969, month = 12, day = 31, hour = 23, min = 59, sec = 58}

-- Normalisation, as mktime does it.
T{year = 2000, month = 13, day = 1, hour = 12}
T{year = 2001, month = 1, day = 1, hour = 12}
T{year = 2000, month = 3, day = 0}
T{year = 2001, month = 3, day = 0}
T{year = 2000, month = 0, day = 1}
T{year = 2000, month = -13, day = 1}
T{year = 2000, month = 25, day = 1}
T{year = 2000, month = 1, day = 1, hour = -1, min = -1, sec = -1}
T{year = 2000, month = 1, day = 1, sec = 1e9}
T{year = 2000, month = 1, day = 366}
T{year = 2000, month = 1, day = -365}
T{year = 2000, month = 1, day = 1, hour = 48, min = 120, sec = 7200}
T{year = 1900, month = 3, day = 1, hour = 0}
T{year = 1600, month = 2, day = 29, hour = 0}
T{year = 1, month = 1, day = 1, hour = 0}
T{year = 0, month = 1, day = 1, hour = 0}
T{year = -1000, month = 6, day = 15}
T{year = 10000, month = 1, day = 1, hour = 0}
T{year = 123456, month = 7, day = 4}

-- Numeric strings and fractions: lua_tointeger truncates.
T{year = "2000", month = "1", day = "1"}
T{year = 2000.9, month = 1.9, day = 1.9, hour = 1.9, min = 1.9, sec = 1.9}
T{year = -2000.5, month = -1.5, day = 1}
T{year = " 0x7D0 ", month = 1, day = 1}

-- Defaults for fields that aren't numbers, and errors for the required ones, in loslib's order.
T{year = 2000, month = 1, day = 1, sec = "x", min = {}, hour = true}
T{year = 2000, month = 1, day = "x"}
T{year = 2000, day = 1}
T{month = 1, day = 1}
T{}
T{day = 1, month = "?"}

-- isdst in a zone without daylight time: true reads the time as an hour ahead of standard time.
T{year = 2026, month = 1, day = 1, hour = 0, isdst = true}
T{year = 2026, month = 1, day = 1, hour = 0, isdst = false}
T{year = 2026, month = 7, day = 1, hour = 0, isdst = true}
T{year = 2026, month = 1, day = 1, hour = 0, isdst = 0}
T{year = 2026, month = 1, day = 1, hour = 0, isdst = "no"}

-- Fields are C ints: 2^31 wraps, NaN and infinities become 0, 1e10 keeps its low 32 bits.
T{year = 2^31, month = 1, day = 1}
T{year = 2^31 - 1, month = 1, day = 1}
T{year = 1e10, month = 1, day = 1}
T{year = 2000, month = 2^31, day = 1}
T{year = 2000, month = 1, day = 2^31 - 1}
T{year = 2000, month = 1, day = -2^31}
T{year = -2^31, month = 1, day = 1}
T{year = 0/0, month = 1, day = 1}
T{year = 1/0, month = 1, day = 1}
T{year = -1/0, month = 1, day = 1}
T{year = 2000, month = 1, day = 1, sec = 2^53}

-- The range of tm_year: the last second it holds, and one past it; the first, and one before.
T{year = 2147485547, month = 12, day = 31, hour = 23, min = 59, sec = 59}
T{year = 2147485547, month = 13, day = 1}
T{year = 2147485547, month = 12, day = 31, hour = 23, min = 59, sec = 60}
T{year = -2147481748, month = 1, day = 1, hour = 0}
T{year = -2147481748, month = 1, day = 1, hour = 0, sec = -1}
T{year = -2147481749, month = 1, day = 1}

-- Through __index, as lua_getfield reads.
T(setmetatable({}, {__index = function(_, k) return ({year = 2010, month = 5, day = 6})[k] end}))
show(pcall(os.time, setmetatable({year = 2010, month = 5}, {__index = function(_, k) error("no " .. k) end})))

-- Argument errors; no argument and nil are the current time.
show(pcall(os.time, 5))
show(pcall(os.time, false))
show(pcall(os.time, "x"))
local now = os.time(nil)
show(type(os.time()), type(now), math.floor(now) == now)

-- os.difftime truncates both to time_t, and checks the second argument first.
show(os.difftime(10, 3), os.difftime(10.9, 0.5), os.difftime(5), os.difftime(-5.5, 2.5), os.difftime("4", "1"))
show(os.difftime(1e300, 0), os.difftime(0/0, 0), os.difftime(0, 2^62), os.difftime(2^62, -2^62))
show(pcall(os.difftime))
show(pcall(os.difftime, "x"))
show(pcall(os.difftime, "x", "y"))
show(pcall(os.difftime, 1, {}))

-- os.clock: a number that doesn't go backwards.
local c1 = os.clock()
local c2 = os.clock()
show(type(c1), c2 >= c1)

-- os.setlocale: only the C locale exists.
show(os.setlocale(), os.setlocale(nil, "time"), os.setlocale("C"), os.setlocale("POSIX"))
show(os.setlocale("xx_YY"), os.setlocale("xx_YY.UTF-8", "time"), os.setlocale("C.UTF-8x"), os.setlocale(5))
show(os.setlocale("C", "numeric"), os.setlocale(nil, nil), os.setlocale("C", "all"), os.setlocale(nil, "collate"))
show(os.setlocale(nil, "ctype"), os.setlocale(nil, "monetary"), os.setlocale())
show(pcall(os.setlocale, "C", "x"))
show(pcall(os.setlocale, nil, 5))
show(pcall(os.setlocale, {}))
show(pcall(os.setlocale, nil, "ALL"))
