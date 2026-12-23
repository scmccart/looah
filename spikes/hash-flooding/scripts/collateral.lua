-- Another script's honest work (making new short strings) after an attacker has loaded N colliding constants.
KEEP = ATTACK and loadstring(ATTACK)
START()
local n = 0
for i = 1, 200000 do n = n + #("k" .. i) end
return n
