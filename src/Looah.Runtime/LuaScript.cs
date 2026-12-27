using System.Collections;
using System.ComponentModel;
using System.Diagnostics.CodeAnalysis;
using Looah.CompilerServices;

namespace Looah;

/// <summary>
/// A script that is part of an assembly, usually with C# generated from its functions (<see cref="LuaScriptsAttribute"/>).
/// Load it with <see cref="LuaEngine.Load(LuaScript, LuaTable?)"/>. It holds nothing of an engine, so all can use it.
/// </summary>
public sealed class LuaScript
{
    /// <summary>Creates a script. Generated code calls this.</summary>
    /// <param name="name">The module name, such as <c>ui.button</c>.</param>
    /// <param name="chunkName">The chunk name, such as <c>@ui/button.lua</c>.</param>
    /// <param name="code">The source and the generated functions.</param>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public LuaScript(string name, string chunkName, CompiledScript code)
    {
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(chunkName);
        ArgumentNullException.ThrowIfNull(code);
        Name = name;
        ChunkName = chunkName;
        Code = code;
    }

    /// <summary>The name by which <c>require</c> finds the script, such as <c>ui.button</c>.</summary>
    public string Name { get; }

    /// <summary>The name that messages use, as <see cref="LuaEngine.Load(string, string, LuaTable?)"/> takes it.</summary>
    public string ChunkName { get; }

    /// <summary>The script's text, without a first line that starts with <c>#</c>.</summary>
    public ReadOnlySpan<byte> Source => Code.Source;

    /// <summary>The source and the generated functions, as given to the constructor.</summary>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public CompiledScript Code { get; }

    /// <summary>The <see cref="Name"/>.</summary>
    public override string ToString() => Name;
}

/// <summary>
/// Scripts by module name. A class marked <see cref="LuaScriptsAttribute"/> has one, and
/// <c>LuaPackageOptions.Scripts</c> lets <c>require</c> find them. To use several sets as one, make a new one of them all:
/// <c>new LuaScriptSet([.. GameScripts.All, .. UiScripts.All])</c>.
/// </summary>
public sealed class LuaScriptSet : IReadOnlyCollection<LuaScript>
{
    private readonly LuaScript[] _scripts;
    private readonly Dictionary<string, LuaScript> _byName;

    /// <summary>Creates a set.</summary>
    /// <exception cref="ArgumentException">Two scripts have the same name.</exception>
    public LuaScriptSet(IEnumerable<LuaScript> scripts)
    {
        ArgumentNullException.ThrowIfNull(scripts);
        _scripts = [.. scripts];
        _byName = new Dictionary<string, LuaScript>(_scripts.Length, StringComparer.Ordinal);
        foreach (var script in _scripts)
        {
            if (!_byName.TryAdd(script.Name, script))
            {
                throw new ArgumentException($"Two scripts have the name '{script.Name}'.", nameof(scripts));
            }
        }
    }

    /// <summary>How many scripts there are.</summary>
    public int Count => _scripts.Length;

    /// <summary>The script with a module name.</summary>
    /// <exception cref="KeyNotFoundException">There is none.</exception>
    public LuaScript this[string name] => _byName[name];

    /// <summary>Finds the script with a module name.</summary>
    public bool TryGet(string name, [NotNullWhen(true)] out LuaScript? script) => _byName.TryGetValue(name, out script);

    /// <inheritdoc/>
    public IEnumerator<LuaScript> GetEnumerator() => ((IEnumerable<LuaScript>)_scripts).GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}

/// <summary>
/// Gives a static partial class the scripts in a folder, compiled with the project:
/// <code>
/// [LuaScripts("scripts")]
/// internal static partial class GameScripts;
///
/// engine.Load(GameScripts.All["ui.button"]);
/// </code>
/// The class gets the property <c>All</c>, a <see cref="LuaScriptSet"/> of every <c>.lua</c> file in the folder and those
/// inside it that the project lists as <c>AdditionalFiles</c>.
/// </summary>
/// <remarks>
/// A file has the module name that <c>require</c> gives it with <c>package.path</c> as <c>?.lua;?/init.lua</c>:
/// <c>ui/button.lua</c> is <c>ui.button</c>, and <c>ui/init.lua</c> is <c>ui</c>. Where the project is compiled without
/// optimization, as in a Debug build, the scripts are interpreted.
/// </remarks>
/// <param name="folder">The folder, relative to the project's, with <c>/</c> between names.</param>
[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class LuaScriptsAttribute(string folder) : Attribute
{
    /// <summary>The folder, relative to the project's.</summary>
    public string Folder { get; } = folder;
}
