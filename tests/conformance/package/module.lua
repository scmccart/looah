-- module (§5.3): the module table with _NAME, _M and _PACKAGE, registered in package.loaded and the globals, the
-- environment of the calling function, the options (package.seeall), nested names, and the name conflict.
package.path = "?.lua;?/init.lua"
package.cpath = ""

-- A module file that uses module(...) with seeall.
local shapes = require("shapes")
print(shapes == package.loaded.shapes, shapes == _G.shapes, shapes._NAME, shapes._PACKAGE, shapes._M == shapes)
print(shapes.area(2, 3), shapes.unit, shapes.print == print, rawget(shapes, "print"))
print(rawget(_G, "unit"), getmetatable(shapes).__index == _G)

-- Nested names make the tables between, and _PACKAGE is the name up to its last dot.
local abc = require("a.b.c")
print(abc == a.b.c, a.b.c._NAME, a.b.c._PACKAGE, type(a), type(a.b), a.b._NAME)
print(abc.where(), abc.private)

-- Without seeall, the module sees no globals.
local function makeplain()
  module("plain")
  x = 1
  return print
end
print(makeplain(), plain.x, rawget(_G, "x"), getfenv(makeplain) == plain)

-- A function calls module directly: its environment changes, the caller's doesn't.
local function setup() module("inner.mod", package.seeall); y = 2 end
setup()
print(inner.mod.y, rawget(_G, "y"), getfenv(1) == _G)

-- A table already in package.loaded is reused; one with a _NAME keeps it.
package.loaded.reused = { _NAME = "kept", z = 3 }
local function reuse() module("reused"); return z end
print(reuse(), package.loaded.reused._NAME, rawget(_G, "reused"))
local existing = { w = 4 }
_G.exists = existing
local function find() module("exists"); return w end
print(find(), exists._NAME, package.loaded.exists == existing)

-- Calling module twice on the same name gives the same table.
local function again() module("shapes"); return area end
print(again() == shapes.area)

-- Options are called with the module, in order.
local seen = {}
local function opt1(m) seen[#seen + 1] = "1:" .. m._NAME end
local function opt2(m) seen[#seen + 1] = "2:" .. m._NAME end
local function withopts() module("opts", opt1, opt2) end
withopts()
print(table.concat(seen, " "))
print(pcall(function() module("badopt", 5) end))

-- Errors.
x = 1
print(pcall(function() module("x") end))
string.sub2 = nil
print(pcall(function() module("string.sub") end))
print(pcall(function() module("print.inner") end))
print(pcall(module, "fromc"))
print(type(fromc), package.loaded.fromc and package.loaded.fromc._NAME)
print(pcall(module))
print(pcall(function() module({}) end))
