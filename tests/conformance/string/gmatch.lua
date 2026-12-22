-- string.gmatch and its 5.0 name string.gfind: captures, empty matches, the literal '^', and iterators used by hand
-- (add-string-library task 3.3).
local function each(s, p)
  local n, out = 0, ""
  for a, b, c in string.gmatch(s, p) do
    n = n + 1
    out = out .. (n > 1 and " | " or "") .. tostring(a)
      .. (b ~= nil and ("," .. tostring(b)) or "") .. (c ~= nil and ("," .. tostring(c)) or "")
  end
  print(n, out)
end

each("hello world from Lua", "%a+")
each("one two  three", "%S+")
each("k1=v1, k2=v2,k3=v3", "(%w+)=(%w+)")
each("abc", "")
each("abc", "()")
each("abc", ".-")
each("abc", "x*")
each("", "")
each("", "a")
each("^a^a", "^a")
each("aaa", "^a")
each("a,b,,c", "([^,]*)")
each("THE (quick) fox", "%f[%a]%a+")
each("f(a)(b(c))d", "%b()")
each("x1y22z333", "%a(%d+)()")
each("hello", "(l)(l)")
each("a.b.c", "%.")
each("12 3.5 -7", "%-?%d+%.?%d*")
each(123123, 2)

-- gfind is the same function's old name.
each("a b", "%a")
print(string.gfind == string.gmatch, type(string.gfind))
for w in string.gfind("a b", "%a") do print(w) end

-- The iterator by hand: it carries on from the last match, and gives nothing once done.
local it = string.gmatch("ab cd", "%a+")
print(it())
print(it())
print(it())
print(it())
print(type(it))

-- Two iterators over one subject are independent.
local i1, i2 = string.gmatch("a b c", "%a"), string.gmatch("a b c", "%a")
print(i1(), i1(), i2(), i1(), i2())

-- Errors come when the iterator runs, not when it is made.
local bad = string.gmatch("abc", "[a")
print(type(bad))
print(pcall(bad))
print(pcall(string.gmatch))
print(pcall(string.gmatch, "x"))
