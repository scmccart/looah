-- Bytes 128-255 are name characters, as in LuaJIT, and a byte-order mark before a chunk is skipped
-- (add-luajit-extensions D3).
local café = 1
local π, naïve = 3.14, "n"
print(café, π, naïve)
ünïcödé = "global"
print(ünïcödé, rawget(_G, "ünïcödé"))
local t = { clé = 5 }
print(t.clé, t["clé"])
function t:méthode() return self.clé * 2 end
print(t:méthode())

-- Names that aren't valid UTF-8, through loadstring.
local f = assert(loadstring("local \255 = 7 local \128x\200 = 8 return \255 + \128x\200, \255"))
print(f())
assert(loadstring("x\255 = 9"))()
print(rawget(_G, "x\255"), #("x\255"))

-- Messages quote such names byte for byte.
print(loadstring("return café café", "=names"))
print(loadstring("return \226\130\172 \240\159\152\128", "=names"))
print(loadstring("local é é", "=names"))
print(loadstring("x = 1 é", "=names"))
print(pcall(loadstring("local é; é()", "=names")))
print(pcall(loadstring("naïve()", "=names")))

-- The byte-order mark.
print(loadstring("\239\187\191return 'bom'")())
print(loadstring("\239\187\191\239\187\191return 1", "=bom"))
print(loadstring("\239\187return 1", "=bom"))
print(loadstring("x = 1 \239\187\191", "=bom"))
print(type(loadstring("\239\187\191", "=bom")), select("#", loadstring("\239\187\191", "=bom")()))
print(pcall(loadstring("\239\187\191\nerror('line 2')", "=bom")))
print(loadstring("\239\187\191local", "=bom"))
