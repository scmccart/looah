-- Frame workload: UI strings rebuilt every frame with .. and tostring.
local entities = {}
local total = 0

function init()
  for i = 1, 200 do entities[i] = { name = "unit" .. i, hp = 100 - i % 50, gold = i * 3 } end
end

function frame(dt)
  for i = 1, #entities do
    local e = entities[i]
    e.hp = e.hp - 1
    if e.hp < 0 then e.hp = 100 end
    local label = e.name .. ": " .. e.hp .. "/100 (" .. tostring(e.gold) .. "g)"
    total = total + #label
  end
end

function checksum() return total end

-- Benchmark entry: one frame at 60 Hz, after init.
init()
function bench() frame(1 / 60) return checksum() end
