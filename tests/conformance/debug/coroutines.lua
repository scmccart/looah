-- needs: debug
-- The thread forms: getinfo, getlocal, setlocal and traceback on suspended, normal, unstarted and dead coroutines.
-- getinfo shows only 5.1's fields: LuaJIT adds "u"'s nparams and isvararg (add-luajit-extensions 1.3).
-- Prints its arguments, with tables and functions shown by type, since their addresses vary.
local function out(...)
  local t = {}
  for i = 1, select("#", ...) do
    local v = select(i, ...)
    t[i] = (type(v) == "table" or type(v) == "function") and type(v) or tostring(v)
  end
  print(table.concat(t, "\t"))
end
local function show(t)
  if t == nil then print("nil") return end
  local keys = {}
  for k in pairs(t) do if k ~= "nparams" and k ~= "isvararg" then keys[#keys + 1] = k end end
  table.sort(keys)
  local out = {}
  for _, k in ipairs(keys) do
    local v = t[k]
    if type(v) == "function" then v = "<function>" end
    out[#out + 1] = k .. "=" .. tostring(v)
  end
  print(table.concat(out, " "))
end

local function body(a)
  local x = a * 2
  local function inner(y)
    local z = y + 1
    coroutine.yield(z)
  end
  inner(x)
  return "done"
end
local co = coroutine.create(body)
out(debug.traceback(co))
show(debug.getinfo(co, 0))
out(coroutine.resume(co, 5))
out(debug.traceback(co))
out(debug.traceback(co, "msg"))
out(debug.traceback(co, "msg", 1))
out(debug.traceback(co, "msg", 2))
out(debug.traceback(co, nil))
show(debug.getinfo(co, 0, "nSlu"))
show(debug.getinfo(co, 1, "nSlu"))
show(debug.getinfo(co, 2, "nSlu"))
show(debug.getinfo(co, 3, "nSlu"))
out(debug.getinfo(co, 1, "f").func ~= nil, debug.getinfo(co, 2, "f").func == body)
out(debug.getlocal(co, 1, 1))
out(debug.getlocal(co, 1, 2))
out(debug.getlocal(co, 1, 3))
out(debug.getlocal(co, 2, 1))
out(debug.getlocal(co, 2, 2))
out(debug.getlocal(co, 2, 3))
out(debug.getlocal(co, 0, 1))
out(debug.setlocal(co, 2, 1, 7))
out(debug.getlocal(co, 2, 1))
out(pcall(debug.getlocal, co, 5, 1))
out(pcall(debug.getinfo, co, 1, "x"))
out(coroutine.resume(co))
out(debug.traceback(co))
out(debug.getinfo(co, 0))

local outer
outer = coroutine.create(function()
  local here = "outer"
  local inner = coroutine.create(function()
    out(debug.traceback(outer, "outer is normal"))
    show(debug.getinfo(outer, 0, "nSl"))
    show(debug.getinfo(outer, 1, "nSl"))
    out(debug.getlocal(outer, 1, 1))
  end)
  coroutine.resume(inner)
end)
coroutine.resume(outer)

local me
me = coroutine.create(function()
  local v = 1
  out(debug.traceback(me, "self"))
  show(debug.getinfo(me, 0, "nS"))
  show(debug.getinfo(me, 1, "nSl"))
  out(debug.getlocal(me, 1, 1))
end)
coroutine.resume(me)

local wrapped = coroutine.wrap(function() out(debug.traceback("wrapped")) coroutine.yield() end)
wrapped()
