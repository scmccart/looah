-- string.gsub: string, table and function replacements, %0-%9 and %%, the match limit, anchors, empty matches,
-- and the replacement errors (add-string-library task 3.4).
local function show(...)
  local t = {}
  for i = 1, select("#", ...) do t[#t + 1] = tostring((select(i, ...))) end
  print(select("#", ...), unpack(t))
end

-- String replacements.
show(string.gsub("hello world", "o", "0"))
show(string.gsub("hello world", "(o)", "[%1]"))
show(string.gsub("hello world", "%w+", "%0 %0"))
show(string.gsub("hello world", "%w+", "%0 %0", 1))
show(string.gsub("hello world", "%w+", "<%0>", 0))
show(string.gsub("hello world", "%w+", "<%0>", -1))
show(string.gsub("hello world", "%w+", "<%0>", 2.9))
show(string.gsub("hello world", "(%w+) (%w+)", "%2 %1"))
show(string.gsub("abc", "%w", "%1%1"))
show(string.gsub("abc", "%w", "%%"))
show(string.gsub("abc", "%w", "%x"))
-- A '%' that ends the replacement adds a zero byte; print stops at one in 5.1, so this shows its bytes.
show(#(string.gsub("abc", "b", "100%")), string.byte((string.gsub("abc", "b", "%")), 2))
show(string.gsub("abc", "", "-"))
show(string.gsub("abc", ".-", "-"))
show(string.gsub("abc", "x*", "-"))
show(string.gsub("", "", "-"))
show(string.gsub("", "x", "-"))
show(string.gsub("abc", "^", ">"))
show(string.gsub("abc", "$", "<"))
show(string.gsub("aaa", "^a", "b"))
show(string.gsub("abc", "^%w", "%0%0"))
show(string.gsub("hello", "()", "%1"))
show(string.gsub("hello", "l()", "%1"))
show(string.gsub("abc", "(", "x"))
show(string.gsub("hello world", "o", 0))
show(string.gsub("x = 1.5", "%d", 2.25))
show(string.gsub(12345, 3, "x"))
show(string.gsub("THE (quick) fox", "%f[%a]%a+", "W"))
show(string.gsub("f(a(b)c)d", "%b()", "[]"))
show(string.gsub("a\0b\0c", "%z", "-"))
show(string.gsub("abc", "b\0x", "-"))
show(string.gsub("  trim  ", "^%s*(.-)%s*$", "%1"))

-- Table replacements: indexed by the first capture, or the whole match.
show(string.gsub("hello world", "(o)", {o = "0"}))
show(string.gsub("$name is $age", "%$(%w+)", {name = "Ann", age = 30}))
show(string.gsub("$name is $missing", "%$(%w+)", {name = "Ann"}))
show(string.gsub("a b c", "%a", {a = false, b = "B"}))
show(string.gsub("abc", "%w", {}))
show(string.gsub("hello", "()", {[1] = "<", [3] = "|"}))
show(string.gsub("abc", "%w", setmetatable({}, {__index = function(t, k) return k:upper() end})))
show(string.gsub("abc", "%w", setmetatable({}, {__index = {b = "B"}})))
show(string.gsub("abc", "%w", setmetatable({}, {__index = setmetatable({}, {__index = {c = "C"}})})))

-- Function replacements: called with the captures, or the whole match.
show(string.gsub("hello world", "%w+", function(w) return w:upper() end))
show(string.gsub("hello world", "%w+", function(w) end))
show(string.gsub("hello world", "%w+", function(w) return false end))
show(string.gsub("hello world", "(%w)(%w*)", function(a, b) return a:upper() .. b end))
show(string.gsub("abc", "%w", function(c) return c:byte() end))
show(string.gsub("abc", "()", function(p) return p end))
show(string.gsub("abc", "%w", function(...) return select("#", ...) end))
show(string.gsub("a,b", "(%w)", function(c) return c .. c, "ignored" end))
local n = 0
show(string.gsub("aaaa", "a", function() n = n + 1 return n end, 2))
print(n)

-- A replacement that calls gsub itself.
show(string.gsub("ab cd", "%w+", function(w)
  return (string.gsub(w, ".", function(c) return c .. "." end))
end))
show(string.gsub("x{a{b}}y", "%b{}", function(inner)
  return (string.gsub(inner:sub(2, -2), "%b{}", function(i) return "<" .. i:sub(2, -2) .. ">" end))
end))

-- Errors.
print(pcall(string.gsub, "abc", "%w", function() return {} end))
print(pcall(string.gsub, "abc", "%w", function() return true end))
print(pcall(string.gsub, "abc", "%w", {a = {}}))
print(pcall(string.gsub, "abc", "%w", {a = print}))
print(pcall(string.gsub, "abc", "%w", "%2"))
print(pcall(string.gsub, "abc", "(%w)", "%2"))
print(pcall(string.gsub, "abc", "%w", "%9"))
print(pcall(string.gsub, "abc", "(%w", "%1"))
print(pcall(string.gsub, "abc", "%w"))
print(pcall(string.gsub, "abc", "%w", true))
print(pcall(string.gsub, "abc", "%w", nil))
print(pcall(string.gsub, "abc", "%w", "x", "y"))
print(pcall(string.gsub, "abc", {}, "x"))
print(pcall(string.gsub, nil, "x", "x"))
print(pcall(string.gsub, "abc", "%w", function() error("boom") end))
local marker = {}
print(select(2, pcall(string.gsub, "abc", "%w", function() error(marker) end)) == marker)
print(pcall(function() return string.gsub("abc", "%w", function() return {} end) end))
