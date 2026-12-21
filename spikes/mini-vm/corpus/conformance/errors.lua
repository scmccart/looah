-- oracle: skip. An uncaught error is reported by the host (lua.exe prints it to stderr with a traceback),
-- and PUC-Rio's message names the variable ("attempt to index local 't'"), which mini-vm does not yet do.
print("before")
local t = nil
local ok = t.field
print("unreachable")
