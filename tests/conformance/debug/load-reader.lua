-- needs: debug
-- What the debug library sees inside load's reader: it was called by load, and load by the chunk.
local function reader()
  for level = 1, 4 do
    local info = debug.getinfo(level, "Snl")
    print(level, info and info.what, info and info.name, info and info.namewhat, info and info.currentline)
  end
  print(debug.traceback("in the reader"))
  return nil
end
local function loader()
  local f = load(reader)
  return f
end
print(type(loader()))

-- Hooks run in it.
local lines = 0
debug.sethook(function() lines = lines + 1 end, "l")
load(function()
  local x = 1
  return nil
end)
debug.sethook()
print(lines)
