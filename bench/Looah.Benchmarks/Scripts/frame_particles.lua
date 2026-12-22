-- Frame workload: short-lived vector tables. Each frame builds two {x=, y=} tables per particle.
local N = 500
local particles = {}

local function add(a, b) return { x = a.x + b.x, y = a.y + b.y } end
local function scale(v, s) return { x = v.x * s, y = v.y * s } end

function init()
  for i = 1, N do
    particles[i] = { pos = { x = i, y = 0 }, vel = { x = 1 + i % 7, y = 0.5 } }
  end
end

function frame(dt)
  for i = 1, N do
    local p = particles[i]
    p.pos = add(p.pos, scale(p.vel, dt))
    if p.pos.x > 1000 then p.pos = { x = 0, y = p.pos.y } end
  end
end

function checksum()
  local s = 0
  for i = 1, N do s = s + particles[i].pos.x + particles[i].pos.y end
  return s
end

-- Benchmark entry: one frame at 60 Hz, after init.
init()
function bench() frame(1 / 60) return checksum() end
