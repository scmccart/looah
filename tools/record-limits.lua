-- Prints PUC-Rio 5.1.5's message for each limit case in tests/Looah.Frontend.Tests/LimitTests.cs.
-- The sources are generated exactly as LimitTests.Source generates them; paste the output into LimitTests.Cases.
-- Usage: lua5.1 tools/record-limits.lua
assert(_VERSION == "Lua 5.1", "run with PUC-Rio Lua 5.1.5")

local function seq(fmt, n, sep)
  local t = {}
  for i = 1, n do t[i] = string.format(fmt, i) end
  return table.concat(t, sep)
end

local jumps = "while x do\n" .. string.rep("x=1 ", 70000) .. "\nend"
local constants = "local t = {" .. seq("%d", 262200, ",") .. "}"
local cases = {
  { "main-locals", seq("local a%d", 201, "\n") },
  { "function-locals", "local function f()\n" .. seq("local a%d", 201, "\n") .. "\nend" },
  { "upvalues", seq("local a%d", 61, "\n") .. "\nfunction f() return " .. seq("a%d", 61, ", ") .. " end" },
  { "upvalues-ok", seq("local a%d", 60, "\n") .. "\nfunction f() return " .. seq("a%d", 60, ", ") .. " end" },
  { "assign-vars", seq("a%d", 199, ", ") .. " = 1" },
  { "assign-vars-ok", seq("a%d", 197, ", ") .. " = 1" },
  { "registers", "f(" .. seq("%d", 300, ", ") .. ")" },
  { "registers-locals", seq("local a%d = 1", 199, "\n") .. "\nf(" .. seq("%d", 60, ", ") .. ")" },
  { "constants", constants },
  { "jumps", jumps },
  { "jumps-then-syntax", jumps .. "\nx = = 1" },
  { "constants-then-syntax", constants .. "\nx = = 1" },
}

for _, case in ipairs(cases) do
  local _, err = loadstring(case[2], "=limit")
  -- "constant table overflow" is raised as a memory error and carries a traceback; keep the first line.
  print(string.format('{ "%s", "%s" },', case[1], (err and err:match("^[^\n]*") or "ok")))
end
