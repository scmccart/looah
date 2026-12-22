-- The stand-alone interpreter's report of an uncaught error object with __tostring: luajit.c prints what it returns
-- (LuaJIT's "command line checks __tostring for errors"), where lua.c 5.1 says the object is not a string.
print("before")
error(setmetatable({}, { __tostring = function() return "from __tostring" end }))
