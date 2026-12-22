-- The %g class: printable characters other than space (LuaJIT 2.1, from Lua 5.2; add-luajit-extensions 3.4).
print(string.gsub("a b\tc", "%g", "x"))
print(string.gsub("a b\tc", "%G", "_"))
local inside, outside = {}, {}
for i = 0, 255 do
  local c = string.char(i)
  if c:find("^%g$") then inside[#inside + 1] = i end
  if not c:find("[%g]") then outside[#outside + 1] = i end
end
print(#inside, inside[1], inside[#inside], #outside)
print(("hello, world!"):match("%g+"), ("  key=value  "):match("^%s*(%g-)%s*$"))
print(string.find("\127\128 x", "[^%g]"), string.find("\127\128 x", "%g"))
