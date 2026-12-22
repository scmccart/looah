namespace Looah.Frontend.Tests;

/// <summary>Both builds of the front end load and compile.</summary>
public class BuildTests
{
    [Theory, MemberData(nameof(FrontendBuilds.Names), MemberType = typeof(FrontendBuilds))]
    public void An_empty_chunk_compiles_to_a_return(string build)
    {
        var listing = FrontendBuilds.Get(build).Describe("");
        Assert.Equal(
            """
            main <input:0,0> (1 instruction)
            0+ params, 2 slots, 0 upvalues, 0 locals, 0 constants, 0 functions
            	1	[1]	RETURN   	0 1
            constants (0):
            locals (0):
            upvalues (0):

            """.ReplaceLineEndings("\n"),
            listing);
    }

    [Fact]
    public void The_builds_are_different_assemblies()
    {
        var a = FrontendBuilds.Get(FrontendBuilds.Net10);
        var b = FrontendBuilds.Get(FrontendBuilds.NetStandard);
        Assert.NotSame(a, b);
        Assert.Equal(a.Describe("x = 1"), b.Describe("x = 1"));
    }
}
