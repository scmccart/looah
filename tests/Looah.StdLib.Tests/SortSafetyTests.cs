namespace Looah.StdLib.Tests;

/// <summary>
/// <c>table.sort</c> under comparators that error, change the table or answer inconsistently (add-table-and-math-libraries
/// D2, D3, "sort survives a hostile comparator"): the sort ends with a result or a Lua error, never a .NET one, a
/// non-mutating comparator leaves the same elements, and the engine stays usable.
/// </summary>
public sealed class SortSafetyTests
{
    private static Lua WithTable()
    {
        var lua = new Lua();
        lua.Engine.Open(LuaLibraries.Table);
        return lua;
    }

    // A Park-Miller generator in Lua, exact in doubles: no math library, and the same numbers on every run.
    private static string Seeded(int seed) => $"local seed = {seed}\n" + Random + "\n";

    private const string Random = """
        local function rand(n)
          seed = (seed * 16807) % 2147483647
          return seed % n
        end
        local function multiset(t, n)
          local counts = {}
          for i = 1, n do local v = t[i] counts[v] = (counts[v] or 0) + 1 end
          return counts
        end
        local function same(a, b)
          for k, v in pairs(a) do if b[k] ~= v then return false end end
          for k, v in pairs(b) do if a[k] ~= v then return false end end
          return true
        end
        """;

    [Fact]
    public void An_error_in_the_comparator_propagates_and_keeps_the_elements()
    {
        var lua = WithTable();
        for (var stopAt = 1; stopAt <= 600; stopAt += 7)
        {
            Assert.Equal("false\tstop\ttrue\n", lua.Run($$"""
                local t = {}
                for i = 1, 100 do t[i] = i * 37 % 101 end
                local calls = 0
                local ok, e = pcall(table.sort, t, function(a, b)
                  calls = calls + 1
                  if calls == {{stopAt}} then error("stop", 0) end
                  return a < b
                end)
                local seen = {}
                for i = 1, 100 do seen[t[i]] = true end
                local all = #t == 100
                for i = 1, 100 do all = all and seen[i] == true end
                print(ok, e, all)
                """));
        }
    }

    [Fact]
    public void An_inconsistent_comparator_gives_some_order_or_the_lua_error_and_keeps_the_elements()
    {
        var lua = WithTable();
        for (var seed = 1; seed <= 300; seed++)
        {
            var output = lua.Run(Seeded(seed) + """
                local t = {}
                local n = rand(200) + 2
                for i = 1, n do t[i] = rand(50) end
                local before = multiset(t, n)
                local ok, e = pcall(table.sort, t, function(a, b) return rand(2) == 0 end)
                print(ok or e, #t == n and same(before, multiset(t, n)))
                """);
            Assert.Contains(output, new[] { "true\ttrue\n", "invalid order function for sorting\ttrue\n" });
        }
    }

    [Fact]
    public void A_comparator_answering_always_true_or_always_false_is_contained()
    {
        var lua = WithTable();
        Assert.Equal("false\tinvalid order function for sorting\ntrue\n", lua.Run("""
            local t = {}
            for i = 1, 500 do t[i] = i end
            print(pcall(table.sort, t, function() return true end))
            print(pcall(table.sort, t, function() return false end))
            """));
    }

    [Theory]
    [InlineData("t[rand(n) + 1] = nil")]
    [InlineData("t[rand(n + 5) + 1] = rand(10)")]
    [InlineData("t[#t + 1] = rand(10)")]
    [InlineData("for i = 1, n do t[i] = nil end")]
    [InlineData("t[rand(n) + 1] = {}")]
    [InlineData("table.sort(t)")]
    [InlineData("table.remove(t, 1)")]
    [InlineData("table.insert(t, 1, rand(10))")]
    public void A_comparator_that_changes_the_table_ends_with_a_result_or_a_lua_error(string change)
    {
        var lua = WithTable();
        for (var seed = 1; seed <= 60; seed++)
        {
            var output = lua.Run(Seeded(seed) + $$"""
                local t = {}
                local n = rand(100) + 2
                for i = 1, n do t[i] = rand(1000) end
                local ok, e = pcall(table.sort, t, function(a, b)
                  if rand(4) == 0 then {{change}} end
                  if type(a) ~= "number" or type(b) ~= "number" then return false end
                  return a < b
                end)
                print(ok or type(e))
                """);
            Assert.Contains(output, new[] { "true\n", "string\n" });
        }

        Assert.Equal("1 2 3\n", lua.Run("local t = {3, 2, 1} table.sort(t) print(table.concat(t, ' '))"));
    }

    [Fact]
    public void Nan_without_a_comparator_is_contained()
    {
        // NaN makes < inconsistent, as an inconsistent comparator does; the inline path falls back to the operator for
        // the nil past the end, which raises the comparison error PUC-Rio raises.
        var lua = WithTable();
        for (var seed = 1; seed <= 100; seed++)
        {
            var output = lua.Run(Seeded(seed) + """
                local t = {}
                local n = rand(60) + 2
                for i = 1, n do t[i] = rand(3) == 0 and 0 / 0 or rand(100) end
                local ok, e = pcall(table.sort, t)
                print(ok or e, #t == n)
                """);
            Assert.Contains(output, new[]
            {
                "true\ttrue\n",
                "attempt to compare nil with number\ttrue\n",
                "attempt to compare number with nil\ttrue\n",
                "invalid order function for sorting\ttrue\n",
            });
        }
    }

    [Fact]
    public void A_comparator_that_sorts_its_own_table_recursively_is_bounded_by_the_nesting_limit()
    {
        var lua = WithTable();
        var output = lua.Run("""
            local t = {5, 4, 3, 2, 1}
            local function cmp(a, b) table.sort(t, cmp) return a < b end
            local ok, e = pcall(table.sort, t, cmp)
            print(ok, type(e))
            """);
        Assert.Equal("false\tstring\n", output);
        Assert.Equal("ok\n", lua.Run("print('ok')"));
    }
}
