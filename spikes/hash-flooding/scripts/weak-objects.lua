-- Objects whose identity hashes are near each other, found from pairs' order in an ordinary table, in a weak table,
-- whose linear probing then makes one cluster of them. No key shares a slot with more than a few others.
local cap = 1; while cap * 3 / 4 < N do cap = cap * 2 end
local keys, pick = {}, MODE == "random" and 1 or 16
if pick == 1 then for i = 1, N do keys[i] = {} end
else
  local all, sorted = {}, {}
  while #keys < N do
    local pool = {}
    for i = 1, cap do pool[{}] = true end           -- cap nodes, so order follows the low bits of the hash
    local n = 0
    for k in pairs(pool) do n = n + 1; if n > cap / pick or #keys == N then break end keys[#keys + 1] = k end
  end
end
START()
local w, s = setmetatable({}, {__mode = "k"}), 0
for i = 1, N do w[keys[i]] = i end
for i = 1, N do s = s + w[keys[i]] end
return s
