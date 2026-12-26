using System.Linq;

namespace Looah.Generators;

/// <summary>Prints the class that implements an interface with a Lua table.</summary>
/// <remarks>
/// It implements all members explicitly, so that none can clash with those of <c>LuaContract</c>, which are written
/// <c>base.X</c>.
/// </remarks>
internal sealed class ContractWriter(ContractModel model) : CodeWriter
{
    private const string Engine = "base.Engine";

    private readonly string[] _keys = model.Members.Where(m => m.Form != ContractForm.Other).Select(m => m.Name).Distinct().ToArray();

    protected override void Type()
    {
        if (model.Containers.Count > 0)
        {
            Line("#pragma warning disable CS0108 // a base class can have an interface of the same name");
        }

        Line($"/// <summary>Implements <see cref=\"{model.Type}\"/> with a Lua table.</summary>");
        Open($"{model.Declaration} : {RuntimeNames.Contract}, {RuntimeNames.ContractInterface}<{model.Name}>, {model.Type}");
        var optional = model.IsRefused ? 0 : model.Members.Count(m => m.IsOptional);
        for (var i = 0; i < optional; i++)
        {
            Line($"private Default{Number(i)}? _default{Number(i)};");
        }

        if (optional > 0)
        {
            Line();
        }

        Line("/// <summary>Makes the contract of a table.</summary>");
        Line("/// <param name=\"engine\">The engine the table belongs to.</param>");
        Line("/// <param name=\"table\">The table.</param>");
        Line($"public {model.Name}({RuntimeNames.Engine} engine, {RuntimeNames.Table} table)");
        Line("    : base(engine, table)");
        Open();
        Close();
        Line();
        Keys(_keys);
        Line($"static {model.Name} {RuntimeNames.ContractInterface}<{model.Name}>.Create({RuntimeNames.Engine} engine, {RuntimeNames.Table} table) => new {model.Name}(engine, table);");
        var index = 0;
        foreach (var member in model.Members)
        {
            Line();
            if (model.IsRefused)
            {
                StandIn(member);
            }
            else
            {
                Member(member, member.IsOptional ? Number(index++) : null);
            }
        }

        index = 0;
        foreach (var member in model.Members.Where(m => m.IsOptional && !model.IsRefused))
        {
            Line();
            Default(member, Number(index++));
        }
    }

    private void StandIn(ContractMember member)
    {
        if (member.Accessors.Count == 0)
        {
            Line(member.Declaration + " => throw null!;");
            return;
        }

        Open(member.Declaration);
        foreach (var accessor in member.Accessors)
        {
            Line(accessor + " => throw null!;");
        }

        Close();
    }

    // Uses the table, or if it has nothing for an optional member, the default of that number.
    private void Member(ContractMember member, string? number)
    {
        var key = Number(System.Array.IndexOf(_keys, member.Name));
        var find = $"base.Find<{model.Name}>({key})";
        var name = Literal(model.Display);
        var fallback = $"(({member.Owner})(_default{number} ??= new Default{number}(this))).{member.Member}";
        if (member.Form == ContractForm.Method)
        {
            var arguments = member.Parameters.Select((p, i) => ToLua(p, "a" + Number(i), Engine, BindingIn(Engine, p)));
            if (model.PassSelf)
            {
                arguments = arguments.Prepend($"new {RuntimeNames.Value}(base.Table)");
            }

            var types = member.Result is { } result ? $"{model.Name}, {result.DeclaredType}, {result.Marshaler}" : model.Name;
            Body(
                member.Declaration, member.Result is not null, $"{fallback}({Arguments(member)})",
                value => $"base.Call<{types}>({string.Join(", ", arguments.Prepend(value).Prepend(name).Prepend(key))})");
            return;
        }

        var type = $"{model.Name}, {member.Result!.DeclaredType}, {member.Result.Marshaler}";
        Open(member.Declaration);
        if (member.Accessors.Contains("get"))
        {
            Body("get", true, fallback, value => $"base.Read<{type}>({key}, {name}, {value})");
        }

        if (member.Accessors.Contains("set"))
        {
            Line($"set => base.Write<{type}>({key}, value);");
        }

        Close();

        void Body(string declaration, bool returns, string otherwise, System.Func<string, string> use)
        {
            if (number is null)
            {
                Line($"{declaration} => {use(find)};");
                return;
            }

            Open(declaration);
            Line($"var found = {find};");
            Open("if (found.IsNil)");
            Line($"{(returns ? "return " : "")}{otherwise};");
            if (!returns)
            {
                Line("return;");
            }

            Close();
            Line();
            Line($"{(returns ? "return " : "")}{use("found")};");
            Close();
        }
    }

    // The interface with the body of one member, as it can only be called on an object that doesn't implement it. The others
    // are the contract's, so that what the body calls reaches the table.
    private void Default(ContractMember optional, string number)
    {
        Open($"private sealed class Default{number}({model.Name} contract) : {RuntimeNames.Contract}(contract), {model.Type}");
        var isFirst = true;
        foreach (var member in model.Members.Where(m => !ReferenceEquals(m, optional)))
        {
            if (!isFirst)
            {
                Line();
            }

            isFirst = false;
            var target = $"(({member.Owner})contract).{member.Member}";
            if (member.Form == ContractForm.Method)
            {
                Line($"{member.Declaration} => {target}({Arguments(member)});");
                continue;
            }

            Open(member.Declaration);
            foreach (var accessor in member.Accessors)
            {
                Line(accessor == "get" ? $"get => {target};" : $"set => {target} = value;");
            }

            Close();
        }

        Close();
    }

    private static string Arguments(ContractMember member) => string.Join(", ", member.Parameters.Select((_, i) => "a" + Number(i)));
}
