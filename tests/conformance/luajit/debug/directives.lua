-- needs: debug
-- What debug says of a chunk with line directives (add-luajit-3-syntax D9). Left out, because LuaJIT differs from Lua 5.1
-- without them too: the main chunk's lastlinedefined, and activelines.
local function describe(source, name)
  for i, f in ipairs { assert(loadstring(source, name or "=chunk"))() } do
    local info = debug.getinfo(f, "S")
    print(i, info.what, info.linedefined, info.lastlinedefined, info.source, info.short_src)
  end
end

describe "return function() end,\nfunction()\n\nend"
describe '# 10\nreturn function() end,\nfunction()\n\nend'
describe '# 10 "a.lua"\nreturn function() end,\nfunction()\n\nend'
describe 'local f = function()\nend\n# 10 "a.lua"\nreturn f, function() end'
describe 'return function()\n# 10 "a.lua"\nend, function() end'

-- linedefined and lastlinedefined are the smallest and the largest line in the function.
describe '\n\n\nreturn function()\n# 2\nreturn 1\nend'
describe 'return function()\n# 50\nx = 1\n# 3\nreturn 1\nend'
describe '\n\n\n\nreturn function()\n# 50 \n\n\n# 3 \nreturn 1\nend'
describe '# 10\nreturn x\n# 5\n-> x, x ->\n# 100\nx'
describe '# 10 "a"\nreturn |a|\n# 20 "b"\n-> do\n# 30 "c"\nend'

-- The current line, and the lines a hook sees.
print(loadstring('# 41\nlocal d = debug.getinfo(1, "Sl")\nreturn d.currentline, d.source, d.what', "=chunk")())
print(loadstring('# 41 "b.lua"\nlocal d = debug.getinfo(1, "Sl")\nreturn d.currentline, d.source, d.short_src', "=chunk")())
local lines = {}
local f = loadstring('# 10\nlocal a = 1\na = 2\n# 5\na = 3\n# 5\na = 4\n# 100 "c"\na = 5\nreturn a', "=chunk")
debug.sethook(function(_, line) lines[#lines + 1] = line end, "l")
f()
debug.sethook()
print(table.concat(lines, " ", 1, 6))

-- Tracebacks.
local trace = loadstring('local function f()\n# 20 "inner"\nlocal t = debug.traceback "t"\nreturn t\nend\n# 30 "outer"\nlocal t = f()\nreturn t', "=chunk")()
for line in trace:gmatch "[^\n]+" do
  if line:find "inner" or line:find "outer" then print(line) end
end
