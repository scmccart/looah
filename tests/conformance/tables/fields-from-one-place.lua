-- One instruction that gets or sets a field of very different tables in turn. Compiled code remembers where it last found
-- the name (speed-up-compiled-code D1), so whatever moves, removes or hides a field must not show the old place.
local function get(t) return t.x end
local function set(t, v) t.x = v end
local function call(t, ...) return t:m(...) end

-- Layouts that have the name in different places, or not at all.
local function layouts()
  local wide = {}
  for i = 1, 40 do wide["k" .. i] = i end
  wide.x = "wide"
  return {
    { x = 1 }, { y = 0, x = 2 }, { y = 0 }, { a = 0, b = 0, c = 0, x = 3 }, {}, wide, { [1] = "one", x = 4 },
    { [true] = 1, x = 5 }, { [true] = 1 }, setmetatable({ x = 6 }, { __mode = "k" }), setmetatable({}, { __mode = "v" }),
  }
end
for round = 1, 3 do
  local seen = {}
  for i, t in ipairs(layouts()) do
    seen[#seen + 1] = tostring(get(t))
    set(t, round * 10 + i)
    seen[#seen + 1] = tostring(get(t))
    set(t, nil)
    seen[#seen + 1] = tostring(get(t))
    set(t, false)
    seen[#seen + 1] = tostring(get(t))
  end
  print(table.concat(seen, " "))
end

-- The same layout, but the field is gone, and comes back.
local a, b = { x = 1, y = 2 }, { x = 3, y = 4 }
print(get(a), get(b))
a.x = nil
print(get(a), get(b))
set(a, 5)
print(get(a), get(b), next({ x = get(a) }))

-- A table that outgrows its layout, and one whose nodes are rebuilt as it grows and shrinks.
local grow = { x = "kept" }
local sum = 0
for i = 1, 200 do
  grow["f" .. i] = i
  if get(grow) == "kept" then sum = sum + 1 end
end
for i = 1, 200 do
  grow["f" .. i] = nil
  grow["g" .. i] = i
  if get(grow) == "kept" then sum = sum + 1 end
end
grow.x = nil
for i = 1, 50 do grow["h" .. i] = i end
print(sum, get(grow))
set(grow, "again")
print(get(grow))

-- Names that are equal strings but were made at run time.
local made = { [("x"):rep(1)] = "made", [string.char(121)] = 1 }
print(get(made))
set(made, "set")
print(made.x, rawget(made, string.char(120)))

-- Metatables that come, change and go under an instruction that has seen the table before.
local t = { y = 1 }
print(get(t))
local mt = { __index = { x = "from the class" } }
setmetatable(t, mt)
print(get(t))
mt.__index = function(_, k) return "computed " .. k end
print(get(t))
t.x = "own"
print(get(t))
t.x = nil
print(get(t))
mt.__index = nil
print(get(t))
local log = {}
mt.__newindex = function(u, k, v) log[#log + 1] = k .. "=" .. tostring(v) rawset(u, k, v) end
set(t, 1)
set(t, 2)
t.x = nil
set(t, 3)
set(t, 4)
print(get(t), table.concat(log, " "))
setmetatable(t, nil)
t.x = nil
set(t, 9)
print(get(t), #log)
print(pcall(set, setmetatable({}, { __newindex = function() error("read-only", 0) end }), 1))

-- A table that is itself a metatable: what is written there must reach the objects at once.
local function setindex(m, v) m.__index = v end
local class = { __index = 0 }
setindex(class, { x = "first" })
local object = setmetatable({}, class)
print(get(object))
setindex(class, { x = "second" })
print(get(object))
setindex(class, nil)
print(get(object))
setindex(class, class)
class.x = "third"
print(get(object))

-- Methods through classes, overridden and restored, with and without fields in the object.
local Base = {} Base.__index = Base
function Base:m(...) return "Base", self.name, select("#", ...) end
local Derived = setmetatable({}, Base) Derived.__index = Derived
local objects = {
  setmetatable({ name = "b" }, Base), setmetatable({ name = "d" }, Derived), setmetatable({ z = 1, name = "z" }, Derived),
}
for step = 1, 4 do
  if step == 2 then function Derived:m() return "Derived", self.name end end
  if step == 3 then objects[1].m = function(self) return "own", self.name end end
  if step == 4 then Derived.m = nil objects[1].m = nil end
  for _, o in ipairs(objects) do print(step, call(o, 1, nil)) end
end
print(("abc").len == string.len, pcall(get, nil))
print(select(2, pcall(get, 1)), get("abc"))
print(pcall(set, nil, 1))
print(pcall(call, {}))

-- Globals: made, removed and replaced under the same instructions, and other environments.
local function getglobal() return G end
local function setglobal(v) G = v end
print(getglobal())
for i = 1, 3 do
  setglobal(i)
  for j = 1, 40 do _G["extra" .. i .. "_" .. j] = j end
  io.write(getglobal(), " ")
  setglobal(nil)
  io.write(tostring(getglobal()), " ")
end
for i = 1, 3 do
  for j = 1, 40 do _G["extra" .. i .. "_" .. j] = nil end
end
print(getglobal())
setglobal("main")
local small = { G = "small" }
setfenv(getglobal, small)
setfenv(setglobal, small)
print(getglobal(), G)
setglobal("changed")
print(getglobal(), small.G, G)
setfenv(getglobal, setmetatable({}, { __index = function(_, k) return "missing " .. k end }))
print(getglobal())
setfenv(setglobal, setmetatable({}, { __newindex = function(_, k, v) print("new", k, v) end }))
setglobal(1)
setglobal(2)
setfenv(getglobal, _G)
print(getglobal())
G = nil

-- pcall between functions: results, errors, and an error through several of them.
local function id(...) return ... end
for i = 1, 3 do
  print(pcall(id), pcall(id, i), (pcall(id, i, i + 1)), select("#", pcall(id, nil, nil)))
  print(pcall(error, { }) == false, select(2, pcall(error, i)), pcall(pcall, error, i))
end
local function deep(n)
  if n == 0 then error("bottom", 0) end
  local ok, e = pcall(deep, n - 1)
  error(tostring(e) .. n % 10, 0)
end
print(select(2, pcall(deep, 30)))
local callable = setmetatable({}, { __call = function(self, x, y) return x, y, self ~= nil end })
print(callable(1, 2), pcall(callable, 3))
