-- needs: debug
-- Names keep their bytes wherever a script can see them, whether or not they are UTF-8 (add-luajit-extensions D3, D-076):
-- in run-time errors, what the debug library returns, and tracebacks. Compile errors are in syntax/names.lua.
local function run(source, ...)
  return assert(loadstring(source, "=names"))(...)
end
local function try(source)
  print(pcall(assert(loadstring(source, "=names"))))
end

-- Every kind of variable an error names: \255 alone, a truncated sequence, and valid UTF-8 beside an invalid byte.
try("local \255 = 1 \255()")
try("local x\226\130 = 1 x\226\130()")
try("g\255()")
try("local t = {} t.k\255.x = 1")
try("local t = {} t:m\255()")
try("local u\255 return (function() u\255() end)()")
try("local \195\169\255 = {} return \195\169\255 + 1")
try("local \240\159\152\128 = {} return \240\159\152\128 .. 'x'")
try("local f\255 = string.rep f\255()")
try("local t = { k\255 = string.rep } t.k\255('a', {})")

-- Names from the debug library equal the bytes in the source.
local name = "v\255\195\169"
print(run("local " .. name .. " = 5 local n, v = debug.getlocal(1, 1) return n, v") == name)
print(run("local " .. name .. " = 5 return (debug.setlocal(1, 1, 6))") == name)
print(debug.getlocal(run("return function(" .. name .. ") end"), 1) == name)
local f = run("local " .. name .. " = 5 return function() return " .. name .. " end")
print(debug.getupvalue(f, 1) == name, select(2, debug.getupvalue(f, 1)), debug.setupvalue(f, 1, 7) == name, f())
for _, source in ipairs({
  "local N = ... N()", "local up = ... (function() up() end)()", "local t = { N = ... } t.N()",
  "local t = { N = ... } t:N()", "N = ... N() N = nil",
}) do
  run((source:gsub("N", name):gsub("up", name)), function()
    local info = debug.getinfo(1, "n")
    print(info.namewhat, info.name == name)
  end)
end

-- And tracebacks, with and without a message.
local function has(text) return text:find("'" .. name .. "'", 1, true) ~= nil and not text:find("\239\191\189", 1, true) end
local caller = "local up = ... local function N() local s = up(MESSAGE) return s end local s = N() return s"
print(has(run((caller:gsub("MESSAGE", ""):gsub("N", name)), debug.traceback)))
print(has(run((caller:gsub("MESSAGE", "'m'"):gsub("N", name)), debug.traceback)))
