-- Proper tail calls (tail-call spike): each chain is far deeper than the 200,000-frame limit, so it only
-- finishes if `return f(args)` reuses the frame.
local N = 1000000

local function count(n, acc)
  if n == 0 then return acc end
  return count(n - 1, acc + 1)
end
print("self", count(N, 0))

local is_even, is_odd
function is_even(n) if n == 0 then return true end return is_odd(n - 1) end
function is_odd(n) if n == 0 then return false end return is_even(n - 1) end
print("mutual", is_even(N), is_odd(N))

-- The chain ends in a .NET (C) function, called in tail position.
local function to_text(n)
  if n == 0 then return tostring(42) end
  return to_text(n - 1)
end
print("native", to_text(N))

-- A tail call passes on every result of the callee, whatever the replaced call expected.
local function two() return 1, 2 end
local function pass() return two() end
local a, b = pass()
print("results", a, b)

-- A closure tail-called after its caller's locals were captured: the upvalue must be closed first.
local function make(n)
  local x = n
  local get = function() return x end
  if n == 0 then return get end
  return make(n - 1)
end
print("upvalue", make(1000)())

-- Not tail calls (deep versions in protected.lua): parentheses, an extra value, an operation after the call.
local function paren(n) if n == 0 then return 0 end return (paren(n - 1)) end
local function extra(n) if n == 0 then return 0 end return extra(n - 1), 1 end
local function arith(n) if n == 0 then return 0 end return 0 + arith(n - 1) end
print("not_tail", paren(100), extra(100), arith(100))
