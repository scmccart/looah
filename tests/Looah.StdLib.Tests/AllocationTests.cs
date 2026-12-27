namespace Looah.StdLib.Tests;

/// <summary>
/// The base functions a script calls in its loops allocate nothing once warm (engine R5, testing R5, add-base-library
/// "Allocation" risk). Each chunk returns the loop to measure, so its setup is not counted.
/// </summary>
public sealed class AllocationTests
{
    [Theory]
    [InlineData("pcall", "local f = function(a, b) return a + b end return function() for i = 1, 100 do pcall(f, i, 1) end end")]
    [InlineData("xpcall", "local h = function(m) return m end local f = function() return 1 end return function() for i = 1, 100 do xpcall(f, h) end end")]
    // xpcall's extra arguments (add-luajit-extensions D4), passed on by moving them down a slot.
    [InlineData("xpcall arguments", "local h = function(m) return m end local f = function(a, b, c) return a + b + c end return function() for i = 1, 100 do xpcall(f, h, i, 2, 3) end end")]
    [InlineData("xpcall host", "local h = function(m) return m end return function() for i = 1, 100 do xpcall(rawequal, h, i, i) end end")]
    [InlineData("xpcall nested", "local h = function(m) return m end local f = function(a) return a end return function() for i = 1, 100 do pcall(xpcall, f, h, i) end end")]
    [InlineData("select", "local function n(...) return select('#', ...), select(2, ...) end return function() for i = 1, 100 do n(1, 2, 3) end end")]
    [InlineData("next", "local t = { a = 1, b = 2, 3 } return function() for i = 1, 100 do local k, v = next(t) while k do k, v = next(t, k) end end end")]
    [InlineData("pairs", "local t = { a = 1, b = 2, 3 } return function() for i = 1, 100 do for k, v in pairs(t) do end end end")]
    [InlineData("ipairs", "local t = { 1, 2, 3 } return function() for i = 1, 100 do for k, v in ipairs(t) do end end end")]
    [InlineData("rawget", "local t = setmetatable({ 1 }, {}) return function() for i = 1, 100 do rawset(t, 1, rawget(t, 1)) rawequal(t, t) end end")]
    [InlineData("type", "return function() for i = 1, 100 do local s = type(i) end end")]
    [InlineData("unpack", "local t = { 1, 2, 3 } local f = function(a, b, c) end return function() for i = 1, 100 do f(unpack(t)) end end")]
    // A vararg function that doesn't use "..." gets 5.1's compatibility "arg" table, so these use it.
    [InlineData("unpack vararg", "local t = { 1, 2, 3 } local f = function(...) return ... end return function() for i = 1, 100 do f(unpack(t)) end end")]
    [InlineData("select vararg", "local f = function(...) return select('#', ...) end return function() for i = 1, 100 do f(1, 2, 3) end end")]
    [InlineData("tostring", "local s = 'x' return function() for i = 1, 100 do tostring(s) end end")]
    [InlineData("assert", "return function() for i = 1, 100 do assert(i, 'm') end end")]
    // Errors caught in the same Lua code make no exception (D-084). A short message comes from the string cache.
    [InlineData("error table", "local e = {} local f = function() error(e) end return function() for i = 1, 100 do pcall(f) end end")]
    [InlineData("error message", "local f = function() error('bad') end return function() for i = 1, 100 do pcall(f) end end")]
    [InlineData("assert fails", "local f = function() assert(false, 'bad') end return function() for i = 1, 100 do pcall(f) end end")]
    [InlineData("fields", "local a, b = { x = 1 }, { y = 1, x = 2 } return function() for i = 1, 100 do local t = i % 2 == 0 and a or b t.x = t.x + 1 G = t.x + (G or 0) end end")]
    [InlineData("methods", "local C = {} C.__index = C function C:add(n) self.n = self.n + n end local o = setmetatable({ n = 0 }, C) return function() for i = 1, 100 do o:add(i) end end")]
    // The string library's simple functions: short results come from the engine's string cache (add-string-library D5).
    [InlineData("string.byte", "local s = 'hello' return function() for i = 1, 100 do local a, b = string.byte(s, 1, 2) end end")]
    [InlineData("string.len", "local s = 'hello' return function() for i = 1, 100 do local n = string.len(s) + s:len() end end")]
    [InlineData("string.sub", "local s = 'hello world' return function() for i = 1, 100 do local a = s:sub(1, 5) local b = string.sub(s, 1) end end")]
    [InlineData("string.upper", "local s = 'hello' return function() for i = 1, 100 do local a = s:upper() local b = s:lower() end end")]
    [InlineData("string.rep", "return function() for i = 1, 100 do local a = ('ab'):rep(4) end end")]
    public void Allocates_nothing_when_warm(string name, string source)
    {
        _ = name;
        new Lua().AssertWarmLoopAllocatesNothing(source);
    }

    // LuaJIT 3's syntax (add-luajit-3-syntax D15). A short function that captures nothing is still a new closure.
    [Theory]
    [InlineData("bit operators", "return function() local x, y = 0, 7 for i = 1, 100 do x = (x & i | y ~ 5) << 3 >> 1 ~>> y x = ~x end end")]
    [InlineData("conditional", "local t = { n = 1 } return function() for i = 1, 100 do local a = i > 50 ? t.n : i end end")]
    [InlineData("navigation", "local t = { a = { f = function(x) return x end } } return function() for i = 1, 100 do local a, b = t?.a?.f?.(i), t.z?.y.x ?? i t.z?.f() end end")]
    [InlineData("compound", "local t = { n = 1, m = {} } return function() for i = 1, 100 do local x = 1 x += i t.n += x t.n %= 9 t.m?.k = i t.m.k -= 1 end end")]
    [InlineData("continue", "return function() for i = 1, 100 do if i % 2 == 0 then continue end local x = i end end")]
    [InlineData("short function", "const f = |a, ...| -> a + select('#', ...) return function() for i = 1, 100 do f(i, 1, 2) end end")]
    public void Luajit_3_syntax_allocates_nothing_when_warm(string name, string source)
    {
        _ = name;
        new Lua().AssertWarmLoopAllocatesNothing(source);
    }

    // Results of 40 bytes or less come from the string cache (add-string-library D5), so a warm format allocates nothing.
    [Theory]
    [InlineData("format %d", "local f = string.format return function() for i = 1, 100 do f('%d', 5) end end")]
    [InlineData("format %5.2f", "local f, x = string.format, 3.14159 return function() for i = 1, 100 do f('%5.2f', x) end end")]
    [InlineData("string.rep separator", "return function() for i = 1, 100 do local a = ('ab'):rep(4, ',') end end")]
    [InlineData("format %a", "local f = string.format return function() for i = 1, 100 do f('%a|%.3A', 0.1, 1e300) end end")]
    [InlineData("format mixed", "local f = string.format return function() for i = 1, 100 do f('%s=%-4x|%+.3e|%g|%c|%q', 'k', 255, 1.5, 0.1, 65, 'a') end end")]
    public void String_functions_allocate_nothing_when_warm(string name, string source)
    {
        _ = name;
        var lua = new Lua();
        lua.Engine.Open(LuaLibraries.String);
        lua.AssertWarmLoopAllocatesNothing(source);
    }
}
