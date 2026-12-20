-- oracle: skip. Error messages differ between implementations.
print("before")
local t = nil
local ok = t.field
print("unreachable")
