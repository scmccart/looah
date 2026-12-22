-- Frame workload: one coroutine per agent; agents finish after a few frames and are replaced.
local agents = {}
local nextId = 0
local score = 0

local function brain(id, life)
  return coroutine.wrap(function(dt)
    local x = 0
    for _ = 1, life do
      x = x + dt * id
      dt = coroutine.yield(true)
    end
    score = score + x
    return false
  end)
end

local function spawn()
  nextId = nextId + 1
  return brain(nextId, 5 + nextId % 20)
end

function init()
  for i = 1, 100 do agents[i] = spawn() end
end

function frame(dt)
  for i = 1, #agents do
    if not agents[i](dt) then agents[i] = spawn() end
  end
end

function checksum() return score end

-- Benchmark entry: one frame at 60 Hz, after init.
init()
function bench() frame(1 / 60) return checksum() end
