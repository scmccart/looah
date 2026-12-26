-- needs: debug
-- c ? a : b (add-luajit-3-syntax D3).
print(true ? 1 : 2, false ? 1 : 2, nil ? 1 : 2, 0 ? 1 : 2, "" ? 1 : 2)

-- Only the operand that is chosen is evaluated.
local log = {}
local function f(name, ...) log[#log + 1] = name return ... end
print(f("c", true) ? f("a", 1) : f("b", 2), f("c", false) ? f("a", 1) : f("b", 2), table.concat(log, " "))

-- One value, wherever it is, and not a tail call.
local function many() return 1, 2, 3 end
local function count(...) return select("#", ...) end
print(count(true ? many() : 0), count(false ? 0 : many()), count((true ? many() : 0)))
local a, b = true ? many() : 0
print(a, b, #{ true ? many() : 0 })
print((function() return true ? many() : 0 end)())
print((function(...) return true ? ... : 0 end)(4, 5))
print((function(...) return false ? 0 : ... end)())
local function depth() return debug.traceback("", 1) end
local function called() local s = true ? depth() : "" return s:find("tail call", 1, true) end
print(called())

-- Conditions of every kind.
local x, y, t = 5, nil, { k = 1 }
print(x > 3 ? "gt" : "le", x > 3 and y ? 1 : 2, x == 5 or y ? 1 : 2, not x ? 1 : 2, !y ? 1 : 2)
print(t.k ? t.k : 0, t.z ? 1 : t.k, #t == 0 ? "empty" : "full", (y and y or x) ? 1 : 2 == nil)

-- Nested: the last operand takes another conditional as it is, and so does the middle one if no name is before its ':'.
local function sign(n) return n < 0 ? "neg" : n == 0 ? "zero" : "pos" end
print(sign(-1), sign(0), sign(1))
print(true ? true ? 1 : 2 : 3, true ? false ? 1 : 2 : 3, false ? true ? 1 : 2 : 3, true ? (x) : 3)
print(true ? (true ? x : y) : 3, false ? 1 : (true ? x : y))

-- A method call in the middle needs brackets of some kind; in the last operand it doesn't.
local o = { n = 7, get = function(self) return self.n end, id = function(self, v) return v end }
print(true ? (o:get()) : 1, false ? 1 : o:get(), true ? #{ o:get(), o:id(3) } : 1,
  true ? o.id(o, o:get()) : 1, true ? t[o:id("k")] : 1, (true ? function() return o:get() end : 1)(), (true ? || -> do return o:get() end : 1)())
