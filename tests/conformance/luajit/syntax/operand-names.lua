-- Which variable an error names after LuaJIT 3's operators (add-luajit-3-syntax D10, D11): the operand itself, the one
-- written last after ?: and ??, and nothing after a chain that ?. can leave.
local function try(f, ...)
  print((select(2, pcall(f, ...))))
end
local t = {}

-- The bit operators, for each kind of variable.
try(function() local a return a & 1 end)
try(function() return t & 1 end)
try(function() return global & 1 end)
try(function() return 1 & t.field end)
try(function() return ~t.a end)
try(function() local s = "10" return s << 1 end)
try(function() local s = "10" return 1 << s end)

-- After ?: and ?? the value is from either operand.
try(function(c) return (c ? t.a : t.b)() end, true)
try(function(c) return (c ? t.a : t.b)() end, false)
try(function() return (t.a ?? t.b)() end)
try(function() return (t.a ?? t.b).c end)
try(function(c) return (c ? t.a : t.b) + 1 end, true)
try(function(c) return (c ? t.a : t.b) | 1 end, false)

-- After ?. the chain has a value from its last step, or nil.
try(function() return t?.a() end)
try(function() return t?.a.b end)
try(function() return (t?.a)() end)
try(function() local a = {} return a?.b?.c + 1 end)
try(function() return t?.a:m() end)
try(function() return t?.m?.() .. "x" end)

-- Tests for nil that aren't these operators name what Lua 5.1 names.
try(function() (t.a == nil and t.b or t.c)() end)
try(function() (t.a ~= nil and t.b or t.c)() end)
try(function() return (t.a == nil and t.b or t.c).d end)
try(function() return (nothing == nil and nothing or other)() end)
try(function() local q = { q = 1 } return (q.q == nil ? t.b : t.c).d end)
try(function() local q = { q = 1 } return (q.q ~= nil ? t.b : t.c).d end)
try(function() return (t.a ?? (t.b ?? t.c))() end)
try(function() return (t.a ?? t.b ?? t.c)() end)
try(function() return (t.a ?? (t.b and t.c or t.d))() end)
try(function() return ((t.a == nil and t.b or t.c) ?? t.d)() end)
try(function() return (t?.a ?? t.b)() end)
try(function() return (t.a ?? t?.b)() end)

-- Compound assignments name what the long form names.
try(function() local a a += 1 end)
try(function() t.a += 1 end)
try(function() t.a ..= "x" end)
try(function() t.a |= 1 end)
try(function() global -= 1 end)
try(function() local a = 1 a += t end)
try(function() local a = 1 a &= t.b end)
try(function() global.x += 1 end)
try(function() global.x = 1 end)
