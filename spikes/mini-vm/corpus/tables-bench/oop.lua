-- Method calls through one- and two-level __index chains, with field updates on instances (table spike).
local Point = {}
Point.__index = Point
function Point.new(x, y) return setmetatable({x = x, y = y}, Point) end
function Point:add(o)
  self.x = self.x + o.x
  self.y = self.y + o.y
end
function Point:len2() return self.x * self.x + self.y * self.y end
local Point3 = setmetatable({}, {__index = Point})
Point3.__index = Point3
function Point3.new(x, y, z) return setmetatable({x = x, y = y, z = z}, Point3) end
function Point3:lenz() return self:len2() + self.z * self.z end
function bench()
  local p = Point.new(0, 0)
  local d = Point.new(1, 2)
  local q = Point3.new(0, 0, 1)
  local s = 0
  for i = 1, 50000 do
    p:add(d)
    q:add(d)
    s = s + q:lenz() % 7 + p:len2() % 3
  end
  return s + p.x + q.y
end
