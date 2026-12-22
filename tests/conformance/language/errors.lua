-- An uncaught error: the stand-alone interpreter's first line of it is recorded after the output.
print("before")
local t = nil
local ok = t.field
print("unreachable")
