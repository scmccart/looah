-- print, collectgarbage, _G and _VERSION.
print()
print(nil)
print(1, nil, "a", false, 2.5)
print("tab\tinside", "nl\ninside")
print(_VERSION, _G._G == _G, _G.print == print)
local mt = { __tostring = function(t) return "T" .. t.n end }
print(setmetatable({ n = 1 }, mt), setmetatable({ n = 2 }, mt))

local saved = tostring
tostring = function(v) return "<" .. type(v) .. ">" end
print(1, "x", nil)
local function with(replacement, ...)
  tostring = replacement
  local results = { pcall(print, ...) }
  tostring = saved
  print(unpack(results))
end
with(function() return 5 end, "x")
with(function() return nil end, "x")
with(function() return {} end, "x")
with(function() error("broken") end, "x")
with(function() return "a", "b" end, "x", "y")
with(nil, "x")
with(nil)
tostring = saved

-- step's result says whether a cycle ended, which depends on the collector (D-065), so only its type is checked.
print(collectgarbage(), collectgarbage("collect"), type(collectgarbage("step")))
print(type(collectgarbage("count")))
print(pcall(collectgarbage, "bogus"))
print(pcall(collectgarbage, 1))
print(collectgarbage("stop"), collectgarbage("restart"))
print(type(collectgarbage("setpause", 200)), type(collectgarbage("setstepmul", 200)))

local weak = setmetatable({}, { __mode = "k" })
weak[{}] = true
collectgarbage()
print(next(weak))
