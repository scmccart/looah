-- Generated frames that yield: resumed by the interpreter from the embedded IR.
function inner(x) local y = coroutine.yield(x * 2) return y + 1 end
function outer(a) local b = a + 10 local r = inner(b) return r + b end
function gen(n) local s = 0 for i = 1, n do s = s + i coroutine.yield(i) end return s end
function guarded(a) local ok, v = pcall(inner, a) return v end
function pairsum(t) local s = 0 for k, v in pairs(t) do s = s + v end return s end
