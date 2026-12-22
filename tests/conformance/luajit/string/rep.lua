-- string.rep's separator (LuaJIT 2.1, from Lua 5.2; add-luajit-extensions 3.4).
local function show(...)
  local ok, r = pcall(string.rep, ...)
  print(ok, ok and ("[" .. r .. "]") or r)
end

show("ab", 3, ",")
show("ab", 1, ",")
show("ab", 0, ",")
show("ab", -1, ",")
show("", 3, ",")
show("", 1, ",")
show("", 3, "")
show("x", 3, nil)
show("x", 3, 5)
show("x", 2.7, "-")
show(5, 2, 0)
show("abc", 10, "<>")
show("x", 2^31, ",")
show("x", 3, {})
show("x", nil, ",")
for n = 1, 17 do
  local s = string.rep("ab", n, "-")
  print(n, #s, s == ("ab-"):rep(n):sub(1, -2))
end
print(("x"):rep(4, "yz"))
