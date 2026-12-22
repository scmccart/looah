-- pending: add-luajit-extensions 3.4 (format's %q, %s and %a)
-- string.format's conversions that LuaJIT 2.1 extends, moved from string/format.lua (add-luajit-extensions 1.3): %q
-- of control characters and other bytes, which reads back; %s and %q of non-strings; %a. Task 3.4 extends this script.
local function show(...)
  local ok, r = pcall(string.format, ...)
  print(ok, r)
end
local named = setmetatable({}, { __tostring = function() return "named" end })

show("%q", "a\r\0b\n")
show("%q", "quote \" backslash \\ tab \t bell \a byte \200 end")
show("%s", named)
show("%s", nil)
show("%s", true)
show("%q", nil)
show("%q", named)
show("%a", 1)
show("%10.3a", 1)
