-- Tail calls under pcall (tail-call spike): an error at the bottom of a deep chain is caught by the pcall
-- above the chain, and a tail call of pcall itself is an ordinary call.
local function fall(n)
  if n == 0 then error({ msg = "bottom" }) end
  return fall(n - 1)
end
local ok, err = pcall(fall, 1000000)
print(ok, err.msg)

local function safe(n) return pcall(fall, n) end
local ok2, err2 = safe(10)
print(ok2, err2.msg)

local function ok_chain(n) if n == 0 then return "done" end return ok_chain(n - 1) end
local ok3, v3 = pcall(ok_chain, 1000000)
print(ok3, v3)

-- Not tail calls, so each overflows the stack as in PUC-Rio: parentheses, an extra value, an operation after the call.
local function paren(n) if n == 0 then return 0 end return (paren(n - 1)) end
local function extra(n) if n == 0 then return 0 end return extra(n - 1), 1 end
local function arith(n) if n == 0 then return 0 end return 0 + arith(n - 1) end
print("paren", (pcall(paren, 1000000)))
print("extra", (pcall(extra, 1000000)))
print("arith", (pcall(arith, 1000000)))
