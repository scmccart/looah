-- Colliding strings for any seed, made in plain Lua. MODE: "random" is the control: as many keys of the same length.
local A, B = "aaaaaaaaaaaaaaaa", "aaaaaaa\225aaaaeaa\225"
local bits = 1; while 2 ^ bits < N do bits = bits + 1 end
if MODE == "random" then B = "aaaaaaabaaaaeaac" end
local keys = {""}
for b = 1, bits do
  local next = {}
  for i = 1, #keys do next[2 * i - 1] = keys[i] .. A; next[2 * i] = keys[i] .. B end
  keys = next
end
START()
local t = {}
for i = 1, N do t[keys[i]] = i end
local s = 0
for i = 1, N do s = s + t[keys[i]] end
return s
