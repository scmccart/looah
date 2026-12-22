-- needs: math
print("a" .. "b" .. "c", "x" .. 1 .. 2)
print('single', "esc\tape", "nl\\n", "q\"uote", "\65\66")
local s = ""
for i = 1, 5 do s = s .. i end
print(s, #s)
print(1.5 .. "", 10 / 4 .. "", -0.0 .. "")
print(math.floor(3.7), math.floor(-3.2), math.abs(-4), math.sqrt(16))
--[[ long
comment ]] print("after comment")
