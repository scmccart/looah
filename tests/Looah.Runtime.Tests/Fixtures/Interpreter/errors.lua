-- Error messages (add-interpreter, lua-errors): each snippet is loaded as chunk "=e" and its error printed.
-- Expected output recorded from PUC-Rio Lua 5.1.5: lua5.1 errors.lua > errors.puc

local snippets = {
  -- arithmetic
  "local a = {} return a + 1",
  "local a = {} return 1 + a",
  "return x + 1",
  "local t = {} return t.x + 1",
  "local t = {} return t.x.y",
  "local t = {} return -t",
  "return {} * 2",
  "local s = 'a' return s - 1",
  "local a, b = 1, {} return a / b",
  "return nil ^ 2",
  "local u = {} return u % 2",
  "up = nil local function f() return up + 1 end return f()",
  "local up local function f() return up + 1 end return f()",
  -- concatenation
  "local t = {} return 'a' .. t",
  "return 1 .. nil",
  "local a = true return a .. 'x'",
  "return x .. 'y'",
  "local t = {} return t.k .. 'z'",
  "return 'a' .. 'b' .. {} .. 'c'",
  -- length
  "local n = 5 return #n",
  "return #nil",
  "local t = {} return #t.f",
  "return #x",
  -- indexing
  "local a return a.b",
  "local a return a[1]",
  "return x.y",
  "return x.y.z",
  "local t = {} return t.a.b",
  "local t = {a = {}} return t.a.b.c",
  "local n = 1 return n.x",
  "local b = false return b[1]",
  "local a a.b = 1",
  "x.y = 1",
  "local t = {} t.a.b = 1",
  "local t = {} t[nil] = 1",
  "local t = {} t[0/0] = 1",
  "local t = {[nil] = 1}",
  "rawset({}, nil, 1)",
  -- calls
  "local f f()",
  "x()",
  "local t = {} t.foo()",
  "local t = {} t:foo()",
  "local t = {} t.a.b()",
  "local s = 'str' s()",
  "local n = 3 n()",
  "(nil)()",
  "local t = {} t[1]()",
  "local u up() local function g() return u() end g()",
  "local u local function g() u() end g()",
  "return (1)()",
  "local function f() end f()()",
  -- comparison
  "return 1 < 'x'",
  "return {} < {}",
  "return nil < 1",
  "return 'a' < 1",
  "return true <= false",
  "local t = {} return t > 1",
  "return function() end < function() end",
  "return 2 >= {}",
  -- for loops
  "for i = 'x', 2 do end",
  "for i = 1, 'y' do end",
  "for i = 1, 2, 'z' do end",
  "for i = nil, 2 do end",
  "for i = 1, {} do end",
  "for i = 1, 2, {} do end",
  "for k in nil do end",
  "for k in 5 do end",
  "local t = {} for k in t do end",
  -- error()
  "error('plain')",
  "error('no position', 0)",
  "error('level two', 2)",
  "error()",
  "error(42)",
  "error(nil)",
  "local function f() error('in f') end f()",
  "local function f() error('caller', 2) end f()",
  -- multiline: the line of the failing instruction
  "local a = 1\nlocal b = 2\nreturn a + nil",
  "local t = {}\n\n\nt.x.y = 1",
  "\n\nlocal function f()\n  return nil .. 'x'\nend\nf()",
  -- globals vs fields vs methods vs upvalues
  "foo.bar()",
  "local obj = {} obj:method()",
  "string_lib.format('x')",
  "local t = setmetatable({}, {__index = function() return nil end}) t.x.y = 1",
  "local a = {} local b = a.x return b.y",
  "local a = {} local b = a return b.c.d",
  "local a, b = {}, nil return a[b].c",
  -- select and pcall argument errors from .NET functions
  "select(0)",
  "select('x')",
  "pcall()",
  "xpcall(print)",
  "setmetatable(1, {})",
  "setmetatable({}, 1)",
  "assert(false)",
  "assert(nil, 'custom')",
  "assert(false, 42)",
  -- syntax errors as loadstring reports them
  "x = ",
  "local 1 = 2",
  "return return",
  "for i = 1 do end",
  "x = 'unfinished",
  "f(",
  "a.b:c = 1",
  "goto = = x",   -- not "goto x", which is LuaJIT's goto (add-luajit-extensions D2)
  "local t = {1, 2,, 3}",
  "if x then",
  "x = }",
  "return 1 +",
  "local function end",
  "x = [[unfinished",
  "x = '\\400'",
  "break",
  "local a <const> = 1",
}

for i = 1, #snippets do
  local f, err = loadstring(snippets[i], "=e")
  if not f then
    print(i, "syntax", err)
  else
    local ok, e = pcall(f)
    print(i, ok, e)
  end
end
