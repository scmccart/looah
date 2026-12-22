-- Method calls on a string (through the string metatable) against calls through the string table.
local s = "the quick brown fox jumps over the lazy dog"

function bench()
  local n = 0
  for i = 1, 20000 do
    local a = s:sub(5, 9)
    local b = string.sub(s, 11, 15)
    n = n + #a + #b + s:byte(i % #s + 1) + #s:upper() + string.len(s)
  end
  return n
end
