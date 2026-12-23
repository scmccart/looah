-- The rules a goto follows and the messages for breaking them, as LuaJIT 2.1 reports them (add-luajit-extensions D2):
-- undefined and duplicate labels, jumps into a local's scope, and a label at the end of a block, which is outside the
-- scope of the block's locals except before 'until'.
local cases = {
  "goto x",
  "do\n  goto\n  x\nend",
  "::a:: ::a::",
  "::a::\n::\na\n::",
  "::a::\n::\na",
  "::a:: do ::a:: end return 1",
  "::l:: ::m:: ::l::",
  "goto f; local x; ::f:: print(x)",
  "goto\nf\nlocal x\n::f:: x = 1",
  "goto f; local x; ::f::",
  "do goto f; local x; ::f:: end",
  "do goto f; local x; ::f:: ; ; end",
  "repeat goto f; local x; ::f:: until x",
  "repeat if x then goto c end local y ::c:: until y",
  "do goto e end local q ::e:: print(q)",
  "local x do goto e end ::e::",
  "goto e; do ::e:: end",
  "function f() ::a:: end ::a:: return 1",
  "repeat local x ::c:: until true goto c",
  "do local a ::l:: ; end",
  "local function f() goto x end",
  "goto a; goto b",
  "::a:: goto b",
  "do goto b end ::a:: do ::b:: end",
  "local x = 1 goto l local y = 2 ::l::",
  "do ::l:: end goto l",
  "local function f() goto l end ::l::",
  "goto l1\nlocal a\ngoto l2\nlocal b\n::l1::\n::l2::\nprint(a)",
  "while true do break ::x:: end",
  "::a",
  ":: 1 ::",
  "x = 1 :: y",
  "x = a::b()",
  "for i = 1, 2 do goto c; local z; ::c:: end return 4",
  "local a goto l local b ::l:: local c",
  "goto l local function f() end ::l:: f()",
  "if x then goto l end local y ::l:: return y",
  "for i = 1, 2 do local a goto c local b ::c:: end",
  "do goto l end local a, b ::l::",
}
for _, src in ipairs(cases) do
  local f, err = loadstring(src, "=rules")
  if f then
    print(string.format("%q", src), "ok", pcall(f))
  else
    print(string.format("%q", src), err)
  end
end
