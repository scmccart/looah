-- Spectral norm of an infinite matrix (array tables, nested calls). Written for this spike.
function bench()
  local function a(i, j)
    local ij = i + j - 1
    return 1.0 / (ij * (ij - 1) * 0.5 + i)
  end
  local function times(out, v, n)
    for i = 1, n do
      local s = 0
      for j = 1, n do s = s + a(i, j) * v[j] end
      out[i] = s
    end
  end
  local function timesTransposed(out, v, n)
    for i = 1, n do
      local s = 0
      for j = 1, n do s = s + a(j, i) * v[j] end
      out[i] = s
    end
  end
  local function atimesTransposed(out, v, tmp, n)
    times(tmp, v, n)
    timesTransposed(out, tmp, n)
  end
  local n = 100
  local u, v, t = {}, {}, {}
  for i = 1, n do u[i] = 1 end
  for i = 1, 10 do
    atimesTransposed(v, u, t, n)
    atimesTransposed(u, v, t, n)
  end
  local vBv, vv = 0, 0
  for i = 1, n do
    local ui, vi = u[i], v[i]
    vBv = vBv + ui * vi
    vv = vv + vi * vi
  end
  return math.sqrt(vBv / vv)
end
