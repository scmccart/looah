-- Metatable behaviour the caches must preserve (table spike).
local Base = {}
Base.__index = Base
function Base.new(x)
  local o = setmetatable({}, Base)
  o.x = x
  return o
end
function Base:get() return self.x end
function Base:kind() return "base" end
local Derived = setmetatable({}, {__index = Base})
Derived.__index = Derived
function Derived.new(x)
  local o = setmetatable({}, Derived)
  o.x = x
  return o
end
function Derived:kind() return "derived" end
local b, d = Base.new(1), Derived.new(2)
print("oop", b:get(), b:kind(), d:get(), d:kind())

local mt = {}
local obj = setmetatable({}, mt)
print("miss", obj.foo)
mt.__index = {foo = "late"}
print("late", obj.foo)
mt.__index = {foo = "changed"}
print("changed", obj.foo)
mt.__index = nil
print("removed", obj.foo)
mt.__index = Base
print("class", obj:kind())
function Base:kind() return "patched" end
print("patched", obj:kind(), b:kind(), d:kind())

local store = {}
local proxy = setmetatable({}, {__newindex = store})
proxy.a = 1
print("newindex", rawget(proxy, "a"), store.a)
local p2 = setmetatable({a = 0}, {__newindex = store})
p2.a = 5
print("existing", rawget(p2, "a"), store.a)
print("rawget", rawget(d, "kind"), rawget(Derived, "kind") ~= nil)
rawset(proxy, "a", 9)
print("rawset", rawget(proxy, "a"), proxy.a)
print("getmetatable", getmetatable(obj) == mt, getmetatable({}) == nil)
