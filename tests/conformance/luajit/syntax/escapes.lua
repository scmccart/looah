-- LuaJIT's string escapes: \xXX, \z and \u{XXX}, and their malformed forms (add-luajit-extensions D3).
local function bytes(s)
  local t = {}
  for i = 1, #s do t[#t + 1] = s:byte(i) end
  return table.concat(t, " ")
end

print(bytes("\x41\x7a"), bytes("\x00\xff\xFF\x0a"), "\x48\x49")
print(bytes("a\z
        b"), bytes("a\z  b"), bytes("a\z"), #"\z

")
print(bytes("\u{48}\u{20AC}"), bytes("\u{0}"), bytes("\u{7F}\u{80}"), bytes("\u{7FF}\u{800}"))
print(bytes("\u{FFFF}\u{10000}"), bytes("\u{10FFFF}"), bytes("\u{000000041}"), bytes("\u{d7ff}\u{e000}"))
print(bytes("\65\066\0677"), bytes("\x41\65\u{41}"), "tab\tnew\\n")

-- Line numbers keep counting through \z.
local f = assert(loadstring("local s = 'a\\z\n\n\n  b'\nerror('here')", "=lines"))
print(pcall(f))

local bad = {
  [["ab\x4"]], [["ab\x4g"]], [["ab\xg"]], [["\x]], [["a\u{110000}"]], [["a\u{d800}"]],
  [["a\u{dfff}"]], [["a\u48"]], [["a\u{}"]], [["a\u{48"]], [["\u{4]], [["\u"]], [["a\u{g}"]],
  [["a\z]], "\"a\\z\n", [["x" .. "\x1"]], "'\\x\n4'",
}
for _, src in ipairs(bad) do
  print(src, loadstring("return " .. src, "=esc"))
end
