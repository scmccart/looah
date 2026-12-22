-- table.concat: separators, ranges, numbers as tostring writes them, raw access and the errors.

local function try(f, ...)
  print(pcall(f, ...))
end

print(table.concat({}))
print(table.concat({}, ","))
print(table.concat({"a", "b", "c"}))
print(table.concat({"a", "b", "c"}, ", "))
print(table.concat({"a", "b", "c"}, ", ", 2))
print(table.concat({"a", "b", "c"}, ", ", 2, 3))
print(table.concat({"a", "b", "c"}, ", ", 3, 3))
print("[" .. table.concat({"a", "b", "c"}, ", ", 3, 2) .. "]")
print("[" .. table.concat({"a", "b", "c"}, ", ", 10, 1) .. "]")
print(table.concat({"a", "b", "c"}, nil, 1, 2))
print(table.concat({"a", "b"}, 0))
print(table.concat({"a", "b"}, 1.5))
print(table.concat({"a", "b", "c"}, "-", "1", "2"))
print(table.concat({"a", "b", "c"}, "-", 1.9, 2.9))
print(table.concat({[0] = "z", "a"}, "-", 0, 1))
print(table.concat({[-1] = "m", [0] = "z", "a"}, "-", -1))
print(table.concat({1, 2.5, -3, 1e100, 1 / 0, -1 / 0, 2 ^ 53, 0.1}, " "))
print(table.concat({100000000000000, 1e15, 123456789012345678}, " "))
print(table.concat({"a\0b", "c"}, "\0") == "a\0b\0c")
print(#table.concat({("x"):rep(1000), ("y"):rep(1000)}, ("-"):rep(10)))
print(table.concat({"only"}, "never"))
try(table.concat, {1, 2, 3, nil, 5}, ",")
print(table.concat({}, ",", 1, 0), select("#", table.concat({}, ",", 1, 0)))

local t = {}
for i = 1, 100 do t[i] = i end
print(table.concat(t, ""))
print(#table.concat(t, ",", 1, 100))

-- Raw access: __index isn't consulted, __len isn't either.
local proxy = setmetatable({}, {__index = function() return 1 end, __len = function() return 3 end})
try(table.concat, proxy, ",", 1, 2)
print("[" .. table.concat(proxy, ",") .. "]")
rawset(proxy, 1, "a")
print(table.concat(proxy, ","))

-- Invalid values.
try(table.concat, {1, {}})
try(table.concat, {1, 2, 3}, ",", 1, 4)
try(table.concat, {true})
try(table.concat, {"a", false, "c"})
try(table.concat, {print})
try(table.concat, {coroutine.create(function() end)})
try(table.concat, {"a", "b"}, ",", 0, 2)
try(table.concat, {setmetatable({}, {__tostring = function() return "x" end})})

-- Argument errors, in the order PUC-Rio checks them.
try(table.concat)
try(table.concat, nil, {})
try(table.concat, nil, ",")
try(table.concat, "abc")
try(table.concat, {}, {})
try(table.concat, {}, ",", "x")
try(table.concat, {}, ",", 1, {})
try(table.concat, {}, ",", {}, "y")

print(pcall(function() return table.concat({1, {}}, ",") end))
print(pcall(function() return table.concat({}, false) end))
