extern alias generators;
using generators::Looah.Generators;

namespace Looah.Generators.Tests;

public sealed class NamingTests
{
    [Theory]
    [InlineData("MaxHealth", "max_health", "maxHealth")]
    [InlineData("Health", "health", "health")]
    [InlineData("HTTPServer", "http_server", "httpServer")]
    [InlineData("ServerHTTP", "server_http", "serverHTTP")]
    [InlineData("ID", "id", "id")]
    [InlineData("PlayerID2", "player_id2", "playerID2")]
    [InlineData("X", "x", "x")]
    [InlineData("X2", "x2", "x2")]
    [InlineData("X2Y", "x2_y", "x2Y")]
    [InlineData("_maxHealth", "max_health", "maxHealth")]
    [InlineData("Max_Health", "max_health", "max_Health")]
    [InlineData("already_snake", "already_snake", "already_snake")]
    [InlineData("_", "_", "_")]
    [InlineData("ÉtatInitial", "état_initial", "étatInitial")]
    public void Names_follow_the_policy(string name, string snake, string camel)
    {
        Assert.Equal(snake, Naming.Apply(NamingPolicy.SnakeCase, name));
        Assert.Equal(camel, Naming.Apply(NamingPolicy.CamelCase, name));
        Assert.Equal(name, Naming.Apply(NamingPolicy.AsDeclared, name));
    }

    [Fact]
    public void Those_of_an_events_methods_too()
    {
        Assert.Equal("add_max_hit", Naming.Join(NamingPolicy.SnakeCase, "add", "max_hit"));
        Assert.Equal("removeMaxHit", Naming.Join(NamingPolicy.CamelCase, "remove", "maxHit"));
        Assert.Equal("AddMaxHit", Naming.Join(NamingPolicy.AsDeclared, "add", "MaxHit"));
        Assert.Equal("AddHit", Naming.Join(NamingPolicy.AsDeclared, "add", "hit"));
    }
}
