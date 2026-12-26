-- Line directives (add-luajit-3-syntax D9): the numbers and names that messages show. debug/directives.lua has debug's.
local function message(source, name)
  local f, e = loadstring(source, name or "=chunk")
  if f then f, e = pcall(f) end
  return (tostring(e):gsub("%c", function(c) return ("\\%d"):format(c:byte()) end))
end

-- The next line gets the number, and the lines after it count on.
print(message "error 'a'")
print(message "\n# 10\nerror 'a'", message "# 10\n\n\nerror 'a'", message "# 10\nx = = 1", message "# 0\nerror 'a'")
print(message "# 10\n# 20\nerror 'a'", message "# 10\nlocal a\n# 5\nerror 'a'", message "# 010\nerror 'a'", message "#\t7 \t\nerror 'a'")
print(message "# 7\r\nerror 'a'", message "# 7\r\n\r\nerror 'a'", message "# 7\r\rerror 'a'")

-- Names: @ is added, unless it starts with @, = or a space. An empty one is a name too. Long ones are shortened as in
-- Lua 5.1, a few bytes later than LuaJIT does.
for _, name in ipairs { "foo.lua", "@foo.lua", "=foo.lua", " foo.lua", "", "=", "@", "a\\nb", "a\\x41\\065\\u{e9}", "\\\"q\\\"", "a\\z  b" } do
  print(message('# 3 "' .. name .. '"\nerror "a"'), message('# 3 "' .. name .. '"\nx = = 1'))
end

-- The name lasts until the next one.
print(message '# 1 "a"\n# 2\nerror "x"', message '# 1 "a"\n# 2 "b"\nerror "x"', message 'x = 1\n# 2 "b"\ny = 2\nx = = 1')

-- A function has the name in force at its end.
print(message 'local function f()\nerror "x"\nend\n# 1 "a"\nf()')
print(message 'local function f()\nerror "x"\n# 9 "a"\nend\n# 1 "b"\nf()')
print(message 'local function f()\n# 9 "a"\nerror "x"\nend\n# 1 "b"\nf()')
print(message 'local f = || -> error("x", 1) or 1\n# 9 "a"\nf()')

-- Not in strings and comments, not after a space, and not where # is an operator.
print(#[[
# 10
]], message "--[[\n# 10\n]] error 'a'", message "-- c\n# 10\nerror 'a'", message "x = 1\n # 10\nerror 'a'")
local t = { 1, 2 }
print(
#t,
# t
)
print(message "return\n#5", message "x =\n#'abc' error(x)")

-- Between any two tokens.
print(message "error(\n# 50\n'a'\n)", message "local a = 1 +\n# 50\n{}", message "local a = {\n# 50\nb = 1,\n# 60\nc = nil .. 1 }")

-- The rest of this script counts from 1000, under another name.
# 1000 "elsewhere.lua"
print(pcall(error, "a", 1), pcall(|| -> (nil)()))
print(select(2, pcall(function() error "b" end)))
# 7
print(select(2, pcall(function() error "c" end)))
