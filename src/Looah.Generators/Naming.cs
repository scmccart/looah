using System.Text;

namespace Looah.Generators;

/// <summary>The runtime's <c>LuaNaming</c>, with the same values.</summary>
internal enum NamingPolicy
{
    SnakeCase,
    CamelCase,
    AsDeclared,
}

/// <summary>What scripts call a member that gives no name (add-generated-objects D2).</summary>
internal static class Naming
{
    public static string Apply(NamingPolicy policy, string name) => policy switch
    {
        NamingPolicy.SnakeCase => Snake(WithoutPrefix(name)),
        NamingPolicy.CamelCase => Camel(WithoutPrefix(name)),
        _ => name,
    };

    /// <summary>
    /// The name of what is done to an event, by a verb in lower case: <c>add_damaged</c>, <c>addDamaged</c> or
    /// <c>AddDamaged</c>.
    /// </summary>
    /// <param name="policy">The policy.</param>
    /// <param name="verb">The verb.</param>
    /// <param name="name">What scripts call the event.</param>
    public static string Join(NamingPolicy policy, string verb, string name) => policy switch
    {
        NamingPolicy.SnakeCase => verb + "_" + name,
        NamingPolicy.CamelCase => verb + Capital(name),
        _ => Capital(verb) + Capital(name),
    };

    private static string Capital(string name) => char.ToUpperInvariant(name[0]) + name.Substring(1);

    // The underscore of a private field, _health.
    private static string WithoutPrefix(string name) => name.TrimStart('_') is { Length: > 0 } rest ? rest : name;

    /// <summary>MaxHealth is max_health, HTTPServer is http_server and X2 is x2.</summary>
    private static string Snake(string name)
    {
        var text = new StringBuilder(name.Length + 4);
        for (var i = 0; i < name.Length; i++)
        {
            if (i > 0 && StartsWord(name, i) && text[text.Length - 1] != '_')
            {
                text.Append('_');
            }

            text.Append(char.ToLowerInvariant(name[i]));
        }

        return text.ToString();
    }

    /// <summary>MaxHealth is maxHealth, HTTPServer is httpServer and X2 is x2.</summary>
    private static string Camel(string name)
    {
        var text = new StringBuilder(name);
        for (var i = 0; i < name.Length && char.IsUpper(name[i]) && (i == 0 || !StartsWord(name, i)); i++)
        {
            text[i] = char.ToLowerInvariant(name[i]);
        }

        return text.ToString();
    }

    // An upper-case letter starts a word after a lower-case letter or a digit, and at the end of a run of capitals when a
    // lower-case letter follows.
    private static bool StartsWord(string name, int i) =>
        char.IsUpper(name[i])
        && (char.IsLower(name[i - 1]) || char.IsDigit(name[i - 1])
            || (char.IsUpper(name[i - 1]) && i + 1 < name.Length && char.IsLower(name[i + 1])));
}
