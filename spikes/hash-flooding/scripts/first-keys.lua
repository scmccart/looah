-- Shapes: 4,000 record types kept alive, whose first keys collide in the root's transitions; then records of them.
local A, B = "aaaaaaaaaaaaaaaa", "aaaaaaa\225aaaaeaa\225"
if MODE == "random" then B = "aaaaaaabaaaaeaac" end
local keys = {""}
for b = 1, 12 do
  local next = {}
  for i = 1, #keys do next[2 * i - 1] = keys[i] .. A; next[2 * i] = keys[i] .. B end
  keys = next
end
local held = {}
for i = 1, 4000 do held[i] = {}; held[i][keys[i]] = i end
START()
local n = 0
for i = 1, N do local r = {}; r[keys[i % 4000 + 1]] = i; n = n + 1 end
return n
