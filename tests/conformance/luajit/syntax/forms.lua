-- What compiles and what doesn't, and the message, for the syntax of add-luajit-3-syntax. The corpus of the front end
-- (tests/Looah.Frontend.Tests/Fixtures/SyntaxErrors) has the main ones on both builds.
local function show(s) return (s:gsub("\n", "\\n"):gsub("\r", "\\r"):gsub("%z", "\\0")) end
function forms(list)
  for _, source in ipairs(list) do
    local f, message = loadstring(source, "=i")
    print(show(source), f and "compiles" or show(message))
  end
end

-- Line directives
forms {
  "#5", "# 5", "# 5\nx = = 1", "x = 1\n# 10 \"foo\"\nx = = 1", "x = 1\n# 10 \"@foo.lua\"\nx = = 1",
  "x = 1\n# 10 \"=foo.lua\"\nx = = 1", "x = 1\n# 10 \" foo.lua\"\nx = = 1", "x = 1\n# 10 \"\"\nx = = 1",
  "x = 1\n# 10 'foo'\nx = = 1", "x = 1\n# 10 x\nx = = 1", "x = 1\n# 10x\n", "x = 1\n# 10 \"foo\" x\n",
  "x = 1\n# 10 \"foo\n", "x = 1\n# 10 -- c\nx = = 1", "x = 1\n#10\nx = = 1", "x = 1\n #10\n",
  "x = 1\n#\t10\t\nx = = 1", "x = 1\n# 1_0\nx = = 1", "x = 1\n# 0\nx = = 1", "x = 1\n# 010\nx = = 1",
  "x = 1\n# 2147483646\nx = = 1", "x = 1\n# 2147483647\nx = = 1", "x = 1\n# 2147483648\nx = = 1",
  "x = 1\n# 4294967296\nx = = 1", "x = 1\n# 99999999999999999999\nx = = 1", "x = 1\n# 2147483390\nx = = 1",
  "x = 1\n# 2147483390\n\n\nx = = 1", "x = 1\n# 2147483645\n\n\n\n\nx = = 1", "x = 1\n# 2147483391\nx = = 1",
  "x = 1\n# 5 \"a\\nb\\x41\"\nx = = 1", "x = 1\n# 5 \"a\\\nb\"\nx = = 1", "x = 1\n# 5 \"a\\z  b\"\nx = = 1",
  "x = 1\n# 5 \"a\\z\n b\"\nx = = 1", "x = 1\n# 5 [[a]]\nx = = 1", "x = 1\n# 10", "x = 1\n# 10\n# 20\nx = = 1",
  "x = 1\n# 10\r\nx = = 1", "x = 1\n# 10 \r\n\r\nx = = 1", "x = [[\n# 10\n]] = 1", "--[[\n# 10\n]] = 1",
  "-- c\n# 10\n = 1", "x = 1\n\n# 10x", "return\n#5\n", "return\n#t", "return\n# t", "x = 1\n#\n10",
  "x = 1\n# 1.5\nx = = 1", "x = 1\n# 10 \"foo\"\"bar\"\n", "x = 1\n# 10\"foo\"\nx = = 1", "x = 1\n# 10\v\nx = = 1",
  "x = (\n# 100 \"foo\"\n1\n", "function f(\n# 1 \"foo\"\n) x\n end x", "x = 1\n# 10 \"a\0b\"\nx = = 1",
  "x = (\n# 10", "x = (\n# 10\n", "x = (\n# 10 \"q\"", "x = (\n#10 \"q\"\n\n", "x = (\n# 10 ",
}

-- const
forms {
  "const x = 1 x = 2", "const x", "const x, y = 1, 2 y = 3", "const x = 1 local x = 2", "const x = 1 const x = 2",
  "const x = 1 function x() end", "const x = 1 local function x() end", "const x = 1 x += 1",
  "const x = 1 for x = 1,2 do end", "const x = 1 for i, x in y do end", "const x = 1 local f = function(x) end",
  "const x = 1 local f = function() x = 1 end", "const x = 1 local f = x -> 1", "const self = 1 function a:b() end",
  "const function f() end f = 1", "const function f() f = 1 end", "const function f() local f end",
  "do const x = 1 end local x = 2 x = 3", "const x = 1 do local y, x = 1 end", "const x = 1, 2 a, x = 1, 2",
  "const x = 1 x, a = 1, 2", "const x = 1 (x) = 2", "const 1", "const", "const = 1 const x = 1",
  "local x const x = 1", "const x = function() local x end", "const x = x local x", "const x <const> = 1",
  "const arg = 1 local f = function(...) return arg end", "goto l const x = 1 ::l::",
  "goto l const x = 1 ::l:: y = 1", "const x = 1\nx\n= = 2", "const x = 1\nx = 2 y", "const x = 1\nx\n,\ny = =",
  "const x = 1\nx", "const x = 1\nx.y = 1", "const x = 1\nx = 2 = 3", "const x = 1\nx +=\n1",
  "const x = 1\nx\n+= = 1", "const x = 1\nfunction\nx\n()\nend", "const x = 1\nlocal\nx\n=\n1", "const x, x = 1, 2",
  "const x, x = 1, 2 x = 1", "const x = 1\nlocal function\nx\n()\nend", "const x = 1 for x = 1, 2 do end",
  "const x = 1\nfor\nx\n,\ny in z do end", "const x = 1 y,\nx = 1, 2",
  "const x = 1 function a.x() end function x.y() end", "const x = 1 function a:b(x) end",
  "const self = 1 function a:b\n(\nx) end", "const f = 1 const function f() end", "const x = 1 f(x -> 1)",
  "const x = 1 f(x\n->\n1)", "const x = 1 f(|x\n,\ny| -> 1)", "const x, y = 1 do local z x, y = 1 end",
  "const x\nx = = 1", "const x = 1 x()", "const x = 1 x?.y = 2", "const x = 1 x?.() x.y += 1", "const x = 1 x",
  "const x = 1 x ? 1 : 2", "const x = 1 x ^ 2", "local const\nx = 1", "const\nx\n= = 1", "const function\n1",
  "const()\nconst\n[1] = 2",
}

-- continue
forms {
  "continue", "do continue end", "while 1 do continue x=1 end", "while 1 do continue; ; end",
  "while 1 do continue;x=1 end", "while 1 do continue end", "x = 1 continue end", "repeat local x continue until x",
  "repeat continue local x until x", "repeat do local z continue end local x until x", "function f() continue end",
  "function f() continue end x = = 1", "local continue = 1 continue = 2 continue()", "do\ncontinue\nend\nx = = 1",
  "\ncontinue\n\ndo continue end\n", "function f()\n\ncontinue\n\nend", "goto a\ncontinue\n", "continue\ngoto a",
  "repeat\nif a then continue end\ndo continue end\nlocal x\nlocal y\nuntil\nx", "repeat do continue end until x",
  "repeat do local q continue end local y, z until x", "repeat local a do continue end local y, z until x",
  "function f() continue\nend\nx = 1", "function f()\ncontinue\n\nend\n\n\nx = 1", "continue\n\n",
  "do continue end goto a", "do goto a end continue", "do\ncontinue end\ndo continue end\n",
  "do continue end function f() goto z end", "repeat if a then continue end local x end",
  "repeat if a then continue end local x until = x", "repeat if a then continue end local x x x until x",
  "while 1 do continue\n", "goto continue ::continue::", "while 1 do goto continue ::continue:: end",
  "while 1 do ::continue:: continue end", "for i=1,2 do if i then continue else continue end end",
  "while 1 do continue; end", "while 1 do continue\n;\n; end",
}

-- Short functions
forms {
  "x = 1 -> 2", "x = 1 ->", "x = ->", "x = |", "x = ||", "x = | |", "x = |a", "x = |a,| -> 1", "x = |a b| -> 1",
  "x = |1| -> 1", "x = |...", "x = |..., a| -> 1", "x = || 1", "x = |a| 1", "x = a -> do", "x = a -> do return 1",
  "x = a ->", "x -> x", "(x -> x)(1)", "x = a ? || -> o:m() : c", "x = || -> n += 1",
  "x = a ? || -> do b:c() end : d", "x = |a, a| -> 1", "x = |a, ...| -> ...", "x = || -> ...", "x = {a -> 1, b}",
  "x = |self| -> self", "x = a -> do\n\n", "x = |a|\n->\ndo\n return\n\n", "x = |a\n,\n", "x = |a|\n1",
  "x = a ->\n\n", "x = x -> x + 1 + y -> y", "x = x -> x, 2", "x = x -> a ? b : c", "x = (a, b) -> 1",
  "x = a.b -> 1", "x = not a -> a", "x = |a| -> |b| -> a + b", "x = a -> b -> a", "f(a -> a, 1)", "f a -> a",
  "x = |a|->a", "x = a-->b", "x = a -> { b = 1 }", "x = a -> do end + 1", "x = a -> a b = 1", "x = |a, ...| -> a",
  "x = |...| -> do end", "x = |a.b| -> 1", "x = |a| do end", "x = a -> (b, c)", "x = |\na\n|\n1", "x = - x -> x",
  "x = 2 ^ x -> x ^ 2", "x = {x -> x, y = z -> z; [1] = |a| -> a}", "return x -> x, y -> y", "f(x -> x)(1)",
  "x = x -> x(1)", "x = |...| -> ...", "x = |...| -> arg", "x = a ? || -> do o:m() end : 1",
}

-- ?. and ??
forms {
  "a ??= 1", "x = ??", "x = ?.", "x = a?.", "x = a?.1", "x = a?.b.", "x = a?.:m", "x = a?.:m()", "x = a:m?.",
  "x = a:m?.()", "x = a:m?.b", "a?.b", "a?.b()", "a?.b = 1", "a?.b, c = 1", "c, a?.b = 1", "function a?.b() end",
  "a?.b += 1", "a?.b() += 1", "x = 1?.5", "x = a ?? b ? c ?? d : e", "for a?.b in c do end", "local a?.b = 1",
  "a?.b:c()", "a?.[1] = 2", "a?.(1)", "x = a?.'s'", "x = a?.{1}", "x = a?.[[s]]", "a:b?.()", "a:b?.c()",
  "x=a?.b?.c?.d", "x = a ?.5 : 1", "true ? o?.:m() : 1", "x = true ? o?.:m() : 1", "x = true ? o:m?.() : 1",
  "x = true ? o?.m : 1", "x = true ? o?.(1) : 1", "x = o.x?.:m?.()", "a?.b = 1, 2", "a?.b() = 1", "a?.b.c, d = 1",
  "(a)?.b = 1", "a?.b.c()", "x = {f?.()}", "f?.() x = 1", "f?.()\n(g)()", "f?.\n(g)", "f\n?.(g)", "x = f?.\n(g)",
  "a ?.b += 1", "a[1]?.b += 1 a.b?.c.d ..= 'x'", "x = a ??\n", "x = a ?? ", "x = 1 ?? 2 ? 3 : 4",
  "while a ?? b do end",
}

-- Conditional expressions
forms {
  "a ? 1", "x = ?", "x = 1 ? 2", "x = 1 ? 2 ; 3", "x = true ? o:m() : 1", "x = true ? a::b", "x = true ? 1 : ",
  "x = a?b", "x = a ? b : c : d", "x = true ? true ? a : b : 3", "x = a ? (b) (c) : d", "x = a ? b.c : d",
  "x = a ? {b:c()} : d", "x = a ? f(b:c()) : d", "x = a ? t[b:c()] : d", "x = a ? function() b:c() end : d",
  "x = a.b ? .c : 1", "return ?", "x = a ? 'x' : 'y'", "x = a ? .5 : 1", "x = a ?\n b\n c", "x = a ? b ? c : d : e",
  "x = a ? b.c : d:e()", "x = a ? -b:c() : d", "x = a ? 1 + b:c() : d", "x = a ? 'x':rep(2) : d",
  "x = a ? ('x'):rep(2) : d", "x = a ? b'x':c() : d", "a? = 1", "if a ? b : c then end",
  "for i = a ? 1 : 2, 3 do end", "x = a ? b : c ::l::", "x = a ? b :: c", "x = a ? {o:m()} : 1",
  "x = a ? f(o:m()) : 1", "x = a ? t[o:m()] : 1", "x = a ? function() o:m() end : 1", "x = a ? (b) : c",
  "x = a ? f{o:m()} : 1", "x = a ? function() o:m() end :b() : 1",
}

-- Numerals
forms {
  "x = 1_x", "x = 1__0_", "x = 0_x10", "x = 0x_ff", "x = 1e+1_0", "x = 1_.5", "x = _1", "x = 1_e", "x = 1.._1",
  "x = 1_e+5", "x = 0_x1p+3", "x = 0_x1e+3", "x = 1e_5", "x = 0x_", "x = 1._5", "x = .5_5", "x = ._5", "x = 1___",
  "x = 0_xg", "x = 1_000 y", "x = 1_0 1_1",
}

-- Empty statements
forms {
  "while 1 do break;; end", "while 1 do break; x=1 end", "return;;", "return 1;; x=1", ";", ";;;",
  "if 1 then ; end", "::a:: ; ::b::",
}

-- Compound assignment and the other operators
forms {
  "a != 3", "x = != 3", "a +== 1", "a + = 1", "a ^= 1", "a ||= 1", "a &&= 1", "a -= 1 a -= 2 return a", "a, b += 1",
  "a() += 1", "(a) += 1", "a ~= 3", "a ~ = 3", "a <= 3", "a >= 3", "a >>= ", "a ~>>= 1", "a ~> 1", "a ..= 'x'",
  "a ... = 1", "a -", "a - 1", "a !", "x = a !b", "a &", "x = <<", "x = >>", "x = ~>>", "x = &&", "x = &", "x = ~",
  "x = !", "x = #!~-a", "x = 1 ~ 2 ~ 3", "x = ~~1", "a = b ~ = 3", "a!b", "local x += 1", "x = $1", "x = `",
  "a, b != 3", "a, b ~= 3", "a.b != 3", "x = 1 != 2", "a, b", "for a != 3", "local a != 3", "function a != 3",
  "a !== 3", "a ~== 3", "a <<== 3", "a -== 3", "a - == 3", "x = 1 ~> 2", "x = 1 ~ > 2", "x = 1 ~>> 2",
  "x = 1 ~ >> 2", "x = ~>> 2", "x = a -", "a ~>= 1", "x = 1e_+5", "x = 0x1p_+3", "a = 1 a += 1, 2",
  "a.b['c'] //= 1", "a += = 1", "a +=", "a ...= 1", "a .. = 'x'", "a |= 1 b &= 2 c <<= 3 d >>= 4 e ~>>= 5 f ~= 6",
  "x = 1 & & 2", "x = !a", "x = ! ! a", "x = a and !b && c || d",
}

-- A ?. in one of several targets, and the last line
forms {
  "a:m?.().x, b = 1, 2", "b, a:m?.().x = 1, 2", "b, a:m?.().x, c = 1, 2, 3", "a:m?.().x = 1", "a:m?.().x += 1",
  "a, b:c?.() d", "a[b?.c], d = 1, 2", "a[b:m?.()], d = 1, 2", "# 2147483379\n\n\n\n\n\n\n\n\n\n\n\nx = 1",
  "# 2147483379\n\n\n\n\n\n\n\n\n\n\n\n\nx = 1", "# 2147483379\n\n\n\n\n\n\n\n\n\n\n\n\n\nx = 1",
}
