-- One coroutine resumed and yielding one value, 100k times.
function bench()
  local gen = coroutine.wrap(function()
    local i = 0
    while true do i = i + 1 coroutine.yield(i) end
  end)
  local s = 0
  for i = 1, 100000 do s = s + gen() end
  return s
end
