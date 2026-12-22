local a, b = 1, 2
if a then return end
if a then return a end
if a then return a, b end
if a then return a + b end
if a then return ... end
if a then return a, ... end
if a then return f() end
if a then return (f()) end
if a then return f(), 1 end
return
