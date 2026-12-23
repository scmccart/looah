-- Writes, beside each script given after the header argument, a .luajit file: the header line, then the message LuaJIT
-- 2.1 gives when the script is loaded with loadstring(source, "=input"). For the front end's syntax-error corpus
-- entries whose behaviour is a LuaJIT extension (add-luajit-extensions D3, D2); the rest are recorded from PUC-Rio by
-- tools/record-syntax-errors.lua. A script that compiles is an error. Run by tools/record-luajit.sh --syntax-errors.
local header = arg[1]
for i = 2, #arg do
  local path = arg[i]
  local f = assert(io.open(path, "rb"))
  local source = f:read("*a")
  f:close()
  local chunk, message = loadstring(source, "=input")
  if chunk then
    error(path .. " compiles; the syntax error corpus holds only rejected scripts")
  end
  local out = assert(io.open((path:gsub("%.lua$", ".luajit")), "wb"))
  out:write(header, "\n", message)
  out:close()
end
