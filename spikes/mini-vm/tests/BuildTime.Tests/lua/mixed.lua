-- Compiled at build time; calls into interpreted functions the host defines, and they call back.
function cfib(n) if n < 2 then return n end return ifib(n - 1) + ifib(n - 2) end
function ceven(n) if n == 0 then return true end return iodd(n - 1) end
function codd(n) if n == 0 then return false end return ieven(n - 1) end
