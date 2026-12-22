-- Writes, beside each script given as an argument, a .puc file holding the message PUC-Rio Lua 5.1.5 gives when the
-- script is loaded with loadstring(source, "=input"). A script that compiles is an error: the corpus is of broken ones.
-- Run by tools/record-frontend-fixtures.sh.
for _, path in ipairs(arg) do
  local f = assert(io.open(path, "rb"))
  local source = f:read("*a")
  f:close()
  local chunk, message = loadstring(source, "=input")
  if chunk then
    error(path .. " compiles; the syntax error corpus holds only rejected scripts")
  end
  local out = assert(io.open((path:gsub("%.lua$", ".puc")), "wb"))
  out:write(message)
  out:close()
end

-- Chunk names: each line of ChunkNames.txt (hex) names the chunk "x = = 1"; the messages go to ChunkNames.puc, in order.
local dir = arg[1]:match("^(.*)/SyntaxErrors/") or "."
local messages = {}
for line in io.lines(dir .. "/ChunkNames.txt") do
  if not line:match("^#") then
    local name = line:gsub("%x%x", function(h) return string.char(tonumber(h, 16)) end)
    local _, message = loadstring("x = = 1", name)
    messages[#messages + 1] = (message:gsub(".", function(c) return string.format("%02x", c:byte()) end))
  end
end
local out = assert(io.open(dir .. "/ChunkNames.puc", "wb"))
out:write(table.concat(messages, "\n") .. "\n")
out:close()
