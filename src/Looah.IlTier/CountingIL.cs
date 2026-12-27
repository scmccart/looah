using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using System.Reflection.Emit;
using CodeLimits = Looah.Frontend.Ir.CodeLimits;
using IL = System.Reflection.Emit.OpCodes;

namespace Looah;

/// <summary>
/// An <see cref="ILGenerator"/> that counts what the .NET JIT counts before it decides to optimize a method. Over one of
/// its limits it makes unoptimized code, even for a <see cref="DynamicMethod"/>: slower than the interpreter, with frames
/// of 8 bytes and more for each instruction (add-il-tier D5).
/// </summary>
[RequiresDynamicCode("Emits IL.")]
internal sealed class CountingIL(ILGenerator il)
{
    private readonly Dictionary<Label, int> _marks = [];
    private readonly HashSet<Label> _targets = [];
    private readonly HashSet<int> _blocks = [0];
    private int _instructions;
    private int _references;

    /// <summary>Whether the JIT optimizes the method, once all of it is emitted.</summary>
    public bool IsOptimizable
    {
        get
        {
            foreach (var target in _targets)
            {
                _blocks.Add(_marks[target]);
            }

            return il.ILOffset <= CodeLimits.MaxSize && _instructions <= CodeLimits.MaxInstructions
                && _references <= CodeLimits.MaxReferences && _blocks.Count <= CodeLimits.MaxBlocks;
        }
    }

    public LocalBuilder DeclareLocal(Type type) => il.DeclareLocal(type);

    public Label DefineLabel() => il.DefineLabel();

    public void MarkLabel(Label label)
    {
        il.MarkLabel(label);
        _marks[label] = il.ILOffset;
    }

    public void Emit(OpCode op)
    {
        il.Emit(op);
        Count(op == IL.Ldarg_0 || op == IL.Ldarg_1);
        if (op.FlowControl == FlowControl.Return)
        {
            _blocks.Add(il.ILOffset);
        }
    }

    public void Emit(OpCode op, LocalBuilder local)
    {
        il.Emit(op, local);
        Count(reference: true);
    }

    public void Emit(OpCode op, int value)
    {
        il.Emit(op, value);
        Count();
    }

    public void Emit(OpCode op, double value)
    {
        il.Emit(op, value);
        Count();
    }

    public void Emit(OpCode op, FieldInfo field)
    {
        il.Emit(op, field);
        Count();
    }

    public void Emit(OpCode op, MethodInfo method)
    {
        il.Emit(op, method);
        Count();
    }

    public void Emit(OpCode op, Label target)
    {
        il.Emit(op, target);
        Count();
        _targets.Add(target);
        _blocks.Add(il.ILOffset);   // what follows any branch is a block, even if nothing gets there
    }

    public void Emit(OpCode op, Label[] targets)
    {
        il.Emit(op, targets);
        Count();
        _targets.UnionWith(targets);
        _blocks.Add(il.ILOffset);
    }

    private void Count(bool reference = false)
    {
        _instructions++;
        _references += reference ? 1 : 0;
    }
}
