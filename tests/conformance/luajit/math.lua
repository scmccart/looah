-- math.log's base (add-luajit-extensions 3.5, design D4): LuaJIT computes log2(x) * (1 / log2(base)), so results are
-- shown to 17 digits, where that differs from log(x) / log(base) in the last bit.
local function show(x, b)
  local r = math.log(x, b)
  print(x, b, r, string.format("%.17g", r))
end
for _, b in ipairs { 2, 10, 3, 5, 7, 16, 0.5, 1, 0, -2, 1/0, 0/0, "2", " 10 " } do
  for _, x in ipairs { 1, 2, 8, 10, 100, 1000, 1e-300, 0.1, 27, 125, 0, -1, 1/0, "8" } do
    show(x, b)
  end
end

-- Without a base, the natural logarithm, as in 5.1; an explicit nil is a base, and an error.
print(math.log(8), math.log(1), math.log(0), string.format("%.17g", math.log(10)))
local function try(f)
  local ok, e = pcall(f)
  print(ok, (string.gsub(e, "^[^:]*:%d+: ", ""))) -- LuaJIT's position before the message isn't a listed extension
end
try(function() return (math.log(8, nil)) end)
try(function() return (math.log(8, {})) end)
try(function() return (math.log(nil, 2)) end)
try(function() return (math.log("x", "y")) end)
try(function() return (math.log()) end)
print(select("#", math.log(8, 2, 99)), math.log(8, 2, "ignored"))
