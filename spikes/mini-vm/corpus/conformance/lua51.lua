-- oracle: skip. Expectations are hand-checked against the Lua 5.1 reference manual:
-- MoonSharp formats numbers with 17 digits and evaluates assignment targets in another order.
print(1 / 0, -1 / 0, 2 ^ 0.5)
print(math.huge, -math.huge, math.pi)
print(tostring(1e15), tostring(1e100), 1e-5, 0.1, 1 / 3, 123456789012345678)
print(2 ^ 53, -2 ^ 63)
-- a % b == a - floor(a/b)*b (manual 2.5.1); strings compare byte-wise in the C locale.
print(7 % -3, -7 % -3, "Z" < "a", "B" < "a")
-- luaO_str2d accepts hexadecimal strings.
print(tonumber("0x1F"), "0x10" + 0)
-- 5.1 manual, section 2.4.3: "In a multiple assignment, Lua first evaluates all values and
-- only then executes the assignments", and the i in a[i] is evaluated before the assignment.
local i = 1
local t = {}
i, t[i] = i + 1, 20
print(i, t[1], t[2])
