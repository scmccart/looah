-- Frame workload: callbacks registered and dropped every frame. Half capture a local, half capture nothing.
local handlers = {}
Fired = 0

local function on(ev, fn)
  local list = handlers[ev]
  if not list then
    list = {}
    handlers[ev] = list
  end
  list[#list + 1] = fn
end

local function emit(ev, a)
  local list = handlers[ev]
  if list then
    for i = 1, #list do list[i](a) end
  end
end

function init() end

function frame(dt)
  handlers = {}
  for i = 1, 50 do
    on("hit", function(a) Fired = Fired + a * i end)
    on("tick", function(a) Fired = Fired + a end)
  end
  emit("hit", 1)
  emit("tick", dt)
end

function checksum() return Fired end

-- Benchmark entry: one frame at 60 Hz, after init.
init()
function bench() frame(1 / 60) return checksum() end
