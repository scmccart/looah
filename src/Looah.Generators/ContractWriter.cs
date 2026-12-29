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

    // Those whose body can run, by number: that of its field and its class. A property is always assigned to the table.
    private readonly ContractMember[] _optional = model.Members
        .Where(m => m.IsOptional && !model.IsRefused && (m.Form == ContractForm.Method || m.Accessors.Contains("get"))).ToArray();

    protected override void Type()
    {
        if (model.Containers.Count > 0)
        {
            Line("#pragma warning disable CS0108 // a base class can have an interface of the same name");
        }

        Line($"/// <summary>Implements <see cref=\"{model.Type}\"/> with a Lua table.</summary>");
        Open($"{model.Declaration} : {RuntimeNames.Contract}, {RuntimeNames.ContractInterface}<{model.Name}>, {model.Type}");
        for (var i = 0; i < _optional.Length; i++)
        {
            Line($"private Default{Number(i)}? _default{Number(i)};");
        }

        if (_optional.Length > 0)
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
        if (model.Members.Any(m => m.Task is not null))
        {
            Line();
            Line($"static bool {RuntimeNames.ContractInterface}<{model.Name}>.UsesScheduler => true;");
        }

        foreach (var member in model.Members)
        {
            Line();
            if (model.IsRefused)
            {
                Implement(member, "throw null!", _ => "throw null!");
            }
            else
            {
                Member(member);
            }
        }

        for (var i = 0; i < _optional.Length; i++)
        {
            Line();
            Default(Number(i), _optional[i]);
        }
    }

    // Prints a member whose body, or that of each accessor, is one expression.
    private void Implement(ContractMember member, string method, System.Func<string, string> accessorOf)
    {
        if (member.Accessors.Count == 0)
        {
            Line($"{member.Declaration} => {method};");
            return;
        }

        Open(member.Declaration);
        foreach (var accessor in member.Accessors)
        {
            Line($"{accessor} => {accessorOf(accessor)};");
        }

        Close();
    }

    // Uses the table, or if it has nothing for an optional member, that one's default.
    private void Member(ContractMember member)
    {
        var number = System.Array.IndexOf(_optional, member) is >= 0 and var i ? Number(i) : null;
        var types = member.Result is { } result ? $"{model.Name}, {result.DeclaredType}, {result.Marshaler}" : model.Name;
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

            string Call(string method, string value) => $"base.{method}<{types}>({string.Join(", ", arguments.Prepend(value).Prepend(name).Prepend(key))})";
            var otherwise = $"{fallback}({member.Arguments})";
            if (member.Task is not { } task)
            {
                Body(member.Declaration, member.Result is not null, otherwise, value => Call("Call", value));
                return;
            }

            // Errors before there is a job, such as for a missing function, fail the task as well.
            var typed = member.Result is { } awaited ? $"<{awaited.DeclaredType}>" : "";
            Open(member.Declaration);
            Open("try");
            Statements(true, $"base.Unstopped({otherwise})", value => task == "Task" ? Call("CallAsync", value) : $"new {RuntimeNames.Tasks}.{task}{typed}({Call("CallAsync", value)})");
            Close();
            Open($"catch ({RuntimeNames.Exception} error)");
            Line($"return {RuntimeNames.Tasks}.{task}.FromException{typed}(error);");
            Close();
            Close();
            return;
        }

        Open(member.Declaration);
        if (member.Accessors.Contains("get"))
        {
            Body("get", true, fallback, value => $"base.Read<{types}>({key}, {name}, {value})");
        }

        if (member.Accessors.Contains("set"))
        {
            Line($"set => base.Write<{types}>({key}, value);");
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
            Statements(returns, otherwise, use);
            Close();
        }

        void Statements(bool returns, string otherwise, System.Func<string, string> use)
        {
            if (number is null)
            {
                Line($"{(returns ? "return " : "")}{use(find)};");
                return;
            }

            Line($"var found = {find};");
            Open("if (found.IsNil)");
            Line("base.EnterDefault();");
            Open("try");
            Line($"{(returns ? "return " : "")}{otherwise};");
            if (!returns)
            {
                Line("return;");
            }

            Close();
            Open("finally");
            Line("base.LeaveDefault();");
            Close();
            Close();
            Line();
            Line($"{(returns ? "return " : "")}{use("found")};");
        }
    }

    // The interface with the body of one member, as it can only be called on an object that doesn't implement it. The others
    // are the contract's, so that what the body calls reaches the table.
    private void Default(string number, ContractMember optional)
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
            Implement(member, $"{target}({member.Arguments})", accessor => accessor == "get" ? target : target + " = value");
        }

        Close();
    }
}
