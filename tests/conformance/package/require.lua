-- require (§5.3): package.loaded first, modules found through package.path beside the script, the sentinel while
-- loading and after a failure, true when a module returns nothing, and 5.1.5's messages.
package.path = "?.lua;?/init.lua"
package.cpath = ""

local function try(...)
  local ok, err = pcall(...)
  print(ok, err)
end

-- A module from a file: its chunk gets the name as its argument, and runs once.
local m = require("counter")
print(m.loads, m.name, require("counter") == m, package.loaded.counter == m)

-- Dots are directories; ?/init.lua finds a package's init file.
print(require("game.ui.button"))
print(require("util"), package.loaded.util)

-- Nothing returned: true. A module that sets package.loaded itself keeps what it set.
print(require("quiet"), package.loaded.quiet)
print(require("selfset"), package.loaded.selfset)

-- A value in package.loaded wins, and false counts as not loaded.
package.loaded.fake = "cached"
print(require("fake"))
package.preload.f2 = function(name) return "loaded " .. name end
package.loaded.f2 = false
print(require("f2"))

-- Not found: the places tried, with the caller's position.
try(function() return require("missing.mod") end)
try(require, "missing")

-- A syntax error, an error raised while loading, and the sentinel left behind.
try(require, "bad")
try(require, "raises")
try(require, "raises")
try(function() return require("raises") end)

-- A module that requires itself.
try(require, "loop")

-- Numbers are names; other values are bad arguments.
package.preload["12"] = function(name) return type(name) .. " " .. name end
print(require(12))
try(require)
try(require, {})

-- require reads package.path, loaders and preload at each call.
package.path = "util/?.lua"
print(require("helper"))
package.path = 5
try(require, "nope")
package.path = {}
try(require, "nope")
package.path = "?.lua"
local preload = package.preload
package.preload = 1
try(require, "nope")
package.preload = preload
local loaders = package.loaders
package.loaders = nil
try(require, "nope")
package.loaders = loaders

-- Replacing package.loaded doesn't change what require caches in.
local loaded = package.loaded
package.loaded = {}
print(require("counter") == m)
package.loaded = loaded

-- A module file's first line is skipped if it starts with '#', as loadfile skips it; line numbers stay right.
local shebang = require("shebang")
print(shebang.name, shebang.where)

-- Templates: empty ones are skipped, and every ? is replaced.
package.path = ";;?.x;?/?.y;;"
try(require, "a.b")
