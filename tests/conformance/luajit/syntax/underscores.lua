-- Underscores in numerals, and empty statements (add-luajit-3-syntax D9).
print(1_000, 1__0_, 0_x10, 0x_ff, 0xf_f, 1e+1_0, 1e1_0, 1_.5, 1._5, .5_5, 1_e2, 1e_2, 1e_+2, 0x1p_+4, 0_x1p4, 0x_1_p_4, 0_, 0__1, 1_0 .. 2_0)
print(1_000_000 == 1000000, -1_0, 2^1_0, ({ 1_0 })[1], 0b1_01 == nil or 0b1_01)

local function try(source)
  local f, message = loadstring("return " .. source, "=n")
  print(source, message or f())
end
try "_1" try "1_x" try "1_e" try "0x_" try "0_xg" try "1_0_z" try "1._" try "._1" try "1.._1" try "1_..1" try "1.5.5" try "1.5_.5"
try "1_0 1_1" try "1_000L" try "0x1p_" try "1_2_3_4_5" try "1e5_" try "0_0_7"

-- Only in source.
print(tonumber "1_0", tonumber("1_0", 10), tonumber "0x_1", pcall(|| -> "1_0" + 1))

-- Semicolons, alone and in rows.
;
;;; print "after three"; ; ;
do ; end
do ;; end
if true then ; print "then" ;; else ; end
for i = 1, 1 do ; end
while true do ; break ; ; end
repeat ; until true
local function f() ; return 1 ;; end
local function g() return ; end
local function h() return ;;; end
print(f(), g(), h());
::l:: ; ;
(print)("not a call of what is before it")
try "1;;" try ";" try "1; x = 1" try "1; end"
local function rejected(source) print(source, select(2, loadstring(source, "=s")) or "compiles") end
rejected "while 1 do break; x = 1 end" rejected "while 1 do continue; x = 1 end" rejected "x = ; 1" rejected "local ; x" rejected ";" rejected ""
rejected "f(;)" rejected "x = {;}" rejected "x = {1;;}" rejected "do return;; end x = 1"
