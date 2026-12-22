-- package.loaders (§5.3): 5.1's four loaders in 5.1's order, called by require with the module name, and what each
-- gives when called directly. package.config and the C loaders over an empty package.cpath.
package.path = "?.lua;?/init.lua"
package.cpath = ""

print(#package.loaders, type(package.preload), type(package.loaded), type(package.loadlib), type(package.seeall))
for i, loader in ipairs(package.loaders) do print(i, type(loader)) end
print(string.format("%q", package.config))
print(package.loaded.package == package, package.loaded._G == _G, package.loaded.string == string)
print(package.loaded.table == table, package.loaded.math == math, package.loaded.coroutine == coroutine)

-- Each loader on its own.
print(package.loaders[1]("x"))
package.preload.p = function(...) return "p", ... end
print(package.loaders[1]("p") == package.preload.p)
local f = package.loaders[2]("mod")
print(type(f), f("mod", "extra"))
print(package.loaders[2]("nope"))
print(select("#", package.loaders[3]("nope")), package.loaders[3]("nope") == "")
print(select("#", package.loaders[4]("nope")), select("#", package.loaders[4]("a.b")), package.loaders[4]("a.b") == "")
print(pcall(package.loaders[1]))

-- preload comes before the file.
package.preload.mod = function(name) return "preloaded " .. name end
print(require("mod"))

-- A loader inserted at 2 runs after preload and before the Lua loader; the strings loaders return make up the message,
-- and other values are ignored.
local calls = {}
table.insert(package.loaders, 2, function(name)
  calls[#calls + 1] = name
  if name == "virtual" then return function(n) return "virtual " .. n end end
  if name == "number" then return 42 end
  return "\n\tno virtual module '" .. name .. "'"
end)
print(#package.loaders, require("virtual"), table.concat(calls, ","))
print(pcall(require, "absent"))
print(pcall(require, "number"))
table.remove(package.loaders, 2)

-- A loader that isn't a function.
package.loaders[5] = "oops"
print(pcall(require, "neither"))
package.loaders[5] = nil
table.insert(package.loaders, 1, 7)
print(pcall(require, "neither"))
table.remove(package.loaders, 1)

-- A loader whose chunk raises: the error passes through, and the module stays marked.
package.preload.boom = function() error({ code = 1 }) end
local ok, e = pcall(require, "boom")
print(ok, type(e), e.code)
print(pcall(require, "boom"))

-- The C path: it must be a string too, and its templates are listed as tried files.
package.cpath = "?.so"
print(pcall(require, "lib.native"))
package.cpath = false
print(pcall(require, "native"))
package.cpath = ""

-- seeall gives a table the globals through __index, keeping a metatable it has.
local t = setmetatable({}, { __call = function() return "called" end })
package.seeall(t)
print(t.print == print, t(), getmetatable(t).__index == _G)
print(pcall(package.seeall, 1))
