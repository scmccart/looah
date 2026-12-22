-- N-body simulation (table fields, floating point, math.sqrt). Written for this spike.
function bench()
  local PI = math.pi
  local SOLAR = 4 * PI * PI
  local DAYS = 365.24
  local function body(x, y, z, vx, vy, vz, m)
    return {x = x, y = y, z = z, vx = vx * DAYS, vy = vy * DAYS, vz = vz * DAYS, m = m * SOLAR}
  end
  local bodies = {
    body(0, 0, 0, 0, 0, 0, 1),
    body(4.84143144246472090, -1.16032004402742839, -0.103622044471123109,
         1.66007664274403694e-03, 7.69901118419740425e-03, -6.90460016972063023e-05, 9.54791938424326609e-04),
    body(8.34336671824457987, 4.12479856412430479, -0.403523417114321381,
         -2.76742510726862411e-03, 4.99852801234917238e-03, 2.30417297573763929e-05, 2.85885980666130812e-04),
    body(12.8943695621391310, -15.1111514016986312, -0.223307578892655734,
         2.96460137564761618e-03, 2.37847173959480950e-03, -2.96589568540237556e-05, 4.36624404335156298e-05),
    body(15.3796971148509165, -25.9193146099879641, 0.179258772950371181,
         2.68067772490389322e-03, 1.62824170038242295e-03, -9.51592254519715870e-05, 5.15138902046611451e-05),
  }
  local n = #bodies

  local function energy()
    local e = 0
    for i = 1, n do
      local a = bodies[i]
      e = e + 0.5 * a.m * (a.vx * a.vx + a.vy * a.vy + a.vz * a.vz)
      for j = i + 1, n do
        local b = bodies[j]
        local dx, dy, dz = a.x - b.x, a.y - b.y, a.z - b.z
        e = e - a.m * b.m / math.sqrt(dx * dx + dy * dy + dz * dz)
      end
    end
    return e
  end

  -- Zero total momentum by adjusting the sun.
  local px, py, pz = 0, 0, 0
  for i = 1, n do
    local b = bodies[i]
    px = px + b.vx * b.m
    py = py + b.vy * b.m
    pz = pz + b.vz * b.m
  end
  bodies[1].vx = -px / SOLAR
  bodies[1].vy = -py / SOLAR
  bodies[1].vz = -pz / SOLAR

  local function advance(dt)
    for i = 1, n do
      local a = bodies[i]
      for j = i + 1, n do
        local b = bodies[j]
        local dx, dy, dz = a.x - b.x, a.y - b.y, a.z - b.z
        local d2 = dx * dx + dy * dy + dz * dz
        local mag = dt / (d2 * math.sqrt(d2))
        local bm, am = b.m * mag, a.m * mag
        a.vx = a.vx - dx * bm
        a.vy = a.vy - dy * bm
        a.vz = a.vz - dz * bm
        b.vx = b.vx + dx * am
        b.vy = b.vy + dy * am
        b.vz = b.vz + dz * am
      end
    end
    for i = 1, n do
      local b = bodies[i]
      b.x = b.x + dt * b.vx
      b.y = b.y + dt * b.vy
      b.z = b.z + dt * b.vz
    end
  end

  local before = energy()
  for step = 1, 20000 do advance(0.01) end
  return energy() - before
end
