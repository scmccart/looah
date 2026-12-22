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
