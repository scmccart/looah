using System.Runtime.CompilerServices;
using Looah;

// One use of each thing the packages bring: the runtime, the standard library, both generators and the compiler.
var options = new LuaEngineOptions();
if (RuntimeFeature.IsDynamicCodeSupported && LuaIlCompiler.IsEnabled)
{
    options = options with { Compiler = new LuaIlCompiler() };
}

using var engine = new LuaEngine(options);
engine.Open(LuaLibraries.Safe);
engine.Open(LuaLibraries.Package(options: new LuaPackageOptions { Scripts = GameScripts.All }));
engine.Globals[engine.CreateString("player")] = engine.Binding<Player.LuaBinding>().ToLua(new Player());

var main = (LuaLoadResult.Loaded)engine.Load(GameScripts.All["main"]);
var greeting = engine.Call(main.Function).AsString().ToString();
var hot = (LuaLoadResult.Loaded)engine.Load("local s = 0 for i = 1, 1e6 do s = s + i end return s", "=hot");
var sum = engine.Call(hot.Function).AsNumber();

Console.WriteLine($"{greeting}, sum {sum}, dynamic code {RuntimeFeature.IsDynamicCodeSupported}");
return greeting == "health 8" && sum == 500000500000 ? 0 : 1;

[LuaObject]
internal sealed partial class Player
{
    [LuaMember]
    public double Health { get; set; } = 1;

    [LuaMember]
    public void Heal(double amount) => Health += amount;
}

[LuaScripts("scripts")]
internal static partial class GameScripts;
