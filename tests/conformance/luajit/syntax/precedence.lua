-- needs: debug
-- How LuaJIT 3's operators group with each other and with 5.1's (add-luajit-3-syntax D1): every pair of binary
-- operators in one expression, for operands that tell the groupings apart, computed from locals and folded from numbers.
local ops = {
  "^", "*", "/", "%", "+", "-", "..", "<<", ">>", "~>>", "&", "~", "|",
  "==", "~=", "!=", "<", ">", "<=", ">=", "and", "&&", "or", "||", "??",
}
local operands = { { 3, 2, 7 }, { 12, 5, 1 }, { 6, 3, 3 }, { -9, 2, 2 }, { false, 0, 4 }, { "nil", 1, 6 }, { 1, "nil", 0 }, { "nil", false, 5 } }

local function show(...)
  local ok, v = pcall(...)
  if not ok then
    return "error"
  end
  return type(v) == "number" and string.format("%.10g", v) or tostring(v)
end

for _, first in ipairs(ops) do
  for _, second in ipairs(ops) do
    local results = {}
    local computed = assert(loadstring("local a, b, c = ... return a " .. first .. " b " .. second .. " c"))
    for i, o in ipairs(operands) do
      local a, b, c = o[1], o[2], o[3]
      if a == "nil" then a = nil end
      if b == "nil" then b = nil end
      results[i] = show(computed, a, b, c)
      local folded = assert(loadstring(string.format("return (%s) %s (%s) %s (%s)", tostring(o[1]), first, tostring(o[2]), second, tostring(o[3]))))
      assert(results[i] == show(folded), first .. second .. i)
    end
    print(first, second, table.concat(results, " "))
  end
end

-- Unary operators bind tighter than all but ^ and the suffixes.
for _, unary in ipairs { "not ", "!", "-", "~", "#" } do
  local results = {}
  for i, op in ipairs(ops) do
    local operand = unary == "#" and "'abc'" or "5"
    results[i] = show(assert(loadstring("return " .. unary .. operand .. " " .. op .. " 2")))
  end
  print(unary, table.concat(results, " "))
end
print(- -2, ~~5, !!5, -~5, ~-5, !~5, - - -2, ~2 ^ 2, -2 ^ -2, 2 ^ -1)

-- The conditional is looser than all of them, and groups to the right.
print(1 + 1 ? 2 + 2 : 3 + 3, nil ?? false ? 1 : 2, false or nil ? 1 : 2, 1 == 2 ? 3 : 4 == 4)
print(false ? 1 : true ? 2 : 3, false ? 1 : false ? 2 : 3, true ? false ? 1 : 2 : 3, true ? true ? 1 : 2 : 3)

-- A short function takes the longest body it can, wherever its arrow is.
local mt = { __add = function(a, b) return type(a) == "function" and a or b end, __concat = function(a, b) return b end }
debug.setmetatable(print, mt)
print((1 + x -> x * 2 + 1)(5), ("s" .. x -> x ? "yes" : "no")(false), (y -> y or 1 ?? 2)(nil))
debug.setmetatable(print, nil)

-- The design's examples.
print(1 | 2 == 3, nil ?? false or 3, nil or false ?? 5, pcall(function() return 1 .. 2 << 1 end))
