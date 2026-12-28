using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;

namespace Looah;

/// <summary>
/// Compiles hot Lua functions to IL while they run. Give it to an engine as <see cref="LuaEngineOptions.Compiler"/>, where
/// code can be made at run time:
/// <code>
/// if (RuntimeFeature.IsDynamicCodeSupported &amp;&amp; LuaIlCompiler.IsEnabled)
/// {
///     options = options with { Compiler = new LuaIlCompiler() };
/// }
/// </code>
/// </summary>
/// <remarks>
/// A NativeAOT build then has none of it, nor does a trimmed one whose project sets the feature switch
/// <c>Looah.IlTier</c> to false. Engines can share a compiler: it holds nothing of theirs.
/// </remarks>
// D-034.
public sealed class LuaIlCompiler : LuaRuntimeCompiler
{
    /// <summary>
    /// The longest function that is tried, in instructions: compiling one takes milliseconds. Many shorter than this are
    /// refused too, as the .NET JIT wouldn't optimize them (<see cref="CountingIL"/>, add-il-tier D5).
    /// </summary>
    internal const int MaxLength = 2_000;

    // What an instruction's machine code and its share of the bookkeeping take, roughly.
    private const int BytesPerInstruction = 256;

    // A function of up to this many instructions is compiled after the calls that the options give.
    private const int UsualLength = 100;

    private readonly LuaIlCompilerOptions _options;
    private readonly int _callHeat;
    private int _compiled;

    /// <summary>Creates a compiler with <paramref name="options"/>, or the defaults.</summary>
    /// <exception cref="ArgumentOutOfRangeException">A threshold or the limit is out of range.</exception>
    [RequiresDynamicCode("Compiles Lua functions with DynamicMethod. Create one only if RuntimeFeature.IsDynamicCodeSupported.")]
    public LuaIlCompiler(LuaIlCompilerOptions? options = null)
    {
        _options = options ?? new LuaIlCompilerOptions();
        _options.Validate();
        _callHeat = Math.Max(1, _options.LoopThreshold / Math.Max(1, _options.CallThreshold));
    }

    /// <summary>
    /// Whether the compiler is worth having here: the feature switch <c>Looah.IlTier</c> is on, as it is by default, and .NET
    /// compiles code made at run time rather than interpret it, which would be slower than looah's interpreter. Test it
    /// together with <see cref="RuntimeFeature.IsDynamicCodeSupported"/>.
    /// </summary>
    [FeatureSwitchDefinition("Looah.IlTier")]
    public static bool IsEnabled =>
        RuntimeFeature.IsDynamicCodeCompiled && (!AppContext.TryGetSwitch("Looah.IlTier", out var enabled) || enabled);

    /// <summary>How many functions this has compiled, for all the engines that share it.</summary>
    public int CompiledFunctions => Volatile.Read(ref _compiled);

    /// <summary>
    /// The last exception from compiling a function, which is a bug in looah: the function stays interpreted. Null if there
    /// has been none.
    /// </summary>
    internal Exception? Failure { get; private set; }

    internal override long CodeLimit => _options.MaxCodeSize;

    internal override int CallHeat => _callHeat;

    // In proportion to the length: the time that compiling takes grows with it, and a script could otherwise buy
    // milliseconds of it with calls that return at once.
    internal override int HeatOf(int length) =>
        (int)Math.Min(int.MaxValue / 2, (long)_options.LoopThreshold * Math.Max(length, UsualLength) / UsualLength);

    internal override void Request(LuaEngine engine, LuaProto proto, bool counting)
    {
        var length = proto.Code.Length;
        if (length > MaxLength)
        {
            proto.Heat = int.MaxValue;
            return;
        }

        proto.Heat = Math.Max(HeatOf(length), 1_000);
        var room = engine.CompiledRoom!;
        var size = SizeOf(length);
        ref var queued = ref counting ? ref proto.QueuedCounting : ref proto.Queued;
        if (queued || !room.TryTake(size))
        {
            return;
        }

        queued = true;
        if (!_options.Background)
        {
            Compile(proto, counting, room);
            return;
        }

        if (!room.TryEnqueue(proto, counting, out var start))
        {
            queued = false;
            room.Release(size);
            return;
        }

        if (start)
        {
            ThreadPool.UnsafeQueueUserWorkItem(static work => work.Compiler.Drain(work.Room), (Compiler: this, Room: room), preferLocal: false);
        }
    }

    // Compiles what an engine has asked for. One function at a time: a mod that warms up takes one core, not all.
    private void Drain(CompiledRoom room)
    {
        while (room.TryNext(out var next))
        {
            Compile(next.Proto, next.Counting, room);
        }
    }

    // Queued stays set, so each form of a function is compiled once, or never if it failed or is too large.
    [UnconditionalSuppressMessage("AOT", "IL3050", Justification = "The constructor requires dynamic code, so there is no instance without it.")]
    private void Compile(LuaProto proto, bool counting, CompiledRoom room)
    {
        var size = SizeOf(proto.Code.Length);
        try
        {
            if (Emitter.Compile(proto, counting, out var entries) is { } function)
            {
                ref var compiled = ref counting ? ref proto.CompiledCounting : ref proto.Compiled;
                Volatile.Write(ref compiled, new CompiledCode(function, entries, new CompiledLease(room, size)));
                Interlocked.Increment(ref _compiled);
                return;
            }
        }
        catch (Exception e) when (!_options.ThrowOnFailure)
        {
            // Not worth the host's process, which it would end on a pool thread: the interpreter runs the function as well.
            Failure = e;
        }

        room.Release(size);
    }

    private static long SizeOf(int length) => 1024 + ((long)length * BytesPerInstruction);
}
