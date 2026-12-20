// Wide objects for the __index dispatch comparison (tasks 6.3/6.4). Written by gen_wide.py; edit that, not this file.
using Looah.Spikes.Interop;

namespace Looah.Spikes.Samples;

[LuaObject(Dispatch = LuaDispatch.Switch)]
public partial class Wide4Switch
{
    [LuaMember("f0")]
    public double F0 { get; set; } = 0;

    [LuaMember("f1")]
    public double F1 { get; set; } = 1;

    [LuaMember("f2")]
    public double F2 { get; set; } = 2;

    [LuaMember("f3")]
    public double F3 { get; set; } = 3;

    [LuaMember("sum")]
    public double Sum() => F0 + F1 + F2 + F3;
}

[LuaObject(Dispatch = LuaDispatch.Frozen)]
public partial class Wide4Frozen
{
    [LuaMember("f0")]
    public double F0 { get; set; } = 0;

    [LuaMember("f1")]
    public double F1 { get; set; } = 1;

    [LuaMember("f2")]
    public double F2 { get; set; } = 2;

    [LuaMember("f3")]
    public double F3 { get; set; } = 3;

    [LuaMember("sum")]
    public double Sum() => F0 + F1 + F2 + F3;
}

[LuaObject(Dispatch = LuaDispatch.Interned)]
public partial class Wide4Interned
{
    [LuaMember("f0")]
    public double F0 { get; set; } = 0;

    [LuaMember("f1")]
    public double F1 { get; set; } = 1;

    [LuaMember("f2")]
    public double F2 { get; set; } = 2;

    [LuaMember("f3")]
    public double F3 { get; set; } = 3;

    [LuaMember("sum")]
    public double Sum() => F0 + F1 + F2 + F3;
}

[LuaObject(Dispatch = LuaDispatch.Switch)]
public partial class Wide16Switch
{
    [LuaMember("f0")]
    public double F0 { get; set; } = 0;

    [LuaMember("f1")]
    public double F1 { get; set; } = 1;

    [LuaMember("f2")]
    public double F2 { get; set; } = 2;

    [LuaMember("f3")]
    public double F3 { get; set; } = 3;

    [LuaMember("f4")]
    public double F4 { get; set; } = 4;

    [LuaMember("f5")]
    public double F5 { get; set; } = 5;

    [LuaMember("f6")]
    public double F6 { get; set; } = 6;

    [LuaMember("f7")]
    public double F7 { get; set; } = 7;

    [LuaMember("f8")]
    public double F8 { get; set; } = 8;

    [LuaMember("f9")]
    public double F9 { get; set; } = 9;

    [LuaMember("f10")]
    public double F10 { get; set; } = 10;

    [LuaMember("f11")]
    public double F11 { get; set; } = 11;

    [LuaMember("f12")]
    public double F12 { get; set; } = 12;

    [LuaMember("f13")]
    public double F13 { get; set; } = 13;

    [LuaMember("f14")]
    public double F14 { get; set; } = 14;

    [LuaMember("f15")]
    public double F15 { get; set; } = 15;

    [LuaMember("sum")]
    public double Sum() => F0 + F1 + F2 + F3 + F4 + F5 + F6 + F7 + F8 + F9 + F10 + F11 + F12 + F13 + F14 + F15;
}

[LuaObject(Dispatch = LuaDispatch.Frozen)]
public partial class Wide16Frozen
{
    [LuaMember("f0")]
    public double F0 { get; set; } = 0;

    [LuaMember("f1")]
    public double F1 { get; set; } = 1;

    [LuaMember("f2")]
    public double F2 { get; set; } = 2;

    [LuaMember("f3")]
    public double F3 { get; set; } = 3;

    [LuaMember("f4")]
    public double F4 { get; set; } = 4;

    [LuaMember("f5")]
    public double F5 { get; set; } = 5;

    [LuaMember("f6")]
    public double F6 { get; set; } = 6;

    [LuaMember("f7")]
    public double F7 { get; set; } = 7;

    [LuaMember("f8")]
    public double F8 { get; set; } = 8;

    [LuaMember("f9")]
    public double F9 { get; set; } = 9;

    [LuaMember("f10")]
    public double F10 { get; set; } = 10;

    [LuaMember("f11")]
    public double F11 { get; set; } = 11;

    [LuaMember("f12")]
    public double F12 { get; set; } = 12;

    [LuaMember("f13")]
    public double F13 { get; set; } = 13;

    [LuaMember("f14")]
    public double F14 { get; set; } = 14;

    [LuaMember("f15")]
    public double F15 { get; set; } = 15;

    [LuaMember("sum")]
    public double Sum() => F0 + F1 + F2 + F3 + F4 + F5 + F6 + F7 + F8 + F9 + F10 + F11 + F12 + F13 + F14 + F15;
}

[LuaObject(Dispatch = LuaDispatch.Interned)]
public partial class Wide16Interned
{
    [LuaMember("f0")]
    public double F0 { get; set; } = 0;

    [LuaMember("f1")]
    public double F1 { get; set; } = 1;

    [LuaMember("f2")]
    public double F2 { get; set; } = 2;

    [LuaMember("f3")]
    public double F3 { get; set; } = 3;

    [LuaMember("f4")]
    public double F4 { get; set; } = 4;

    [LuaMember("f5")]
    public double F5 { get; set; } = 5;

    [LuaMember("f6")]
    public double F6 { get; set; } = 6;

    [LuaMember("f7")]
    public double F7 { get; set; } = 7;

    [LuaMember("f8")]
    public double F8 { get; set; } = 8;

    [LuaMember("f9")]
    public double F9 { get; set; } = 9;

    [LuaMember("f10")]
    public double F10 { get; set; } = 10;

    [LuaMember("f11")]
    public double F11 { get; set; } = 11;

    [LuaMember("f12")]
    public double F12 { get; set; } = 12;

    [LuaMember("f13")]
    public double F13 { get; set; } = 13;

    [LuaMember("f14")]
    public double F14 { get; set; } = 14;

    [LuaMember("f15")]
    public double F15 { get; set; } = 15;

    [LuaMember("sum")]
    public double Sum() => F0 + F1 + F2 + F3 + F4 + F5 + F6 + F7 + F8 + F9 + F10 + F11 + F12 + F13 + F14 + F15;
}

[LuaObject(Dispatch = LuaDispatch.Switch)]
public partial class Wide64Switch
{
    [LuaMember("f0")]
    public double F0 { get; set; } = 0;

    [LuaMember("f1")]
    public double F1 { get; set; } = 1;

    [LuaMember("f2")]
    public double F2 { get; set; } = 2;

    [LuaMember("f3")]
    public double F3 { get; set; } = 3;

    [LuaMember("f4")]
    public double F4 { get; set; } = 4;

    [LuaMember("f5")]
    public double F5 { get; set; } = 5;

    [LuaMember("f6")]
    public double F6 { get; set; } = 6;

    [LuaMember("f7")]
    public double F7 { get; set; } = 7;

    [LuaMember("f8")]
    public double F8 { get; set; } = 8;

    [LuaMember("f9")]
    public double F9 { get; set; } = 9;

    [LuaMember("f10")]
    public double F10 { get; set; } = 10;

    [LuaMember("f11")]
    public double F11 { get; set; } = 11;

    [LuaMember("f12")]
    public double F12 { get; set; } = 12;

    [LuaMember("f13")]
    public double F13 { get; set; } = 13;

    [LuaMember("f14")]
    public double F14 { get; set; } = 14;

    [LuaMember("f15")]
    public double F15 { get; set; } = 15;

    [LuaMember("f16")]
    public double F16 { get; set; } = 16;

    [LuaMember("f17")]
    public double F17 { get; set; } = 17;

    [LuaMember("f18")]
    public double F18 { get; set; } = 18;

    [LuaMember("f19")]
    public double F19 { get; set; } = 19;

    [LuaMember("f20")]
    public double F20 { get; set; } = 20;

    [LuaMember("f21")]
    public double F21 { get; set; } = 21;

    [LuaMember("f22")]
    public double F22 { get; set; } = 22;

    [LuaMember("f23")]
    public double F23 { get; set; } = 23;

    [LuaMember("f24")]
    public double F24 { get; set; } = 24;

    [LuaMember("f25")]
    public double F25 { get; set; } = 25;

    [LuaMember("f26")]
    public double F26 { get; set; } = 26;

    [LuaMember("f27")]
    public double F27 { get; set; } = 27;

    [LuaMember("f28")]
    public double F28 { get; set; } = 28;

    [LuaMember("f29")]
    public double F29 { get; set; } = 29;

    [LuaMember("f30")]
    public double F30 { get; set; } = 30;

    [LuaMember("f31")]
    public double F31 { get; set; } = 31;

    [LuaMember("f32")]
    public double F32 { get; set; } = 32;

    [LuaMember("f33")]
    public double F33 { get; set; } = 33;

    [LuaMember("f34")]
    public double F34 { get; set; } = 34;

    [LuaMember("f35")]
    public double F35 { get; set; } = 35;

    [LuaMember("f36")]
    public double F36 { get; set; } = 36;

    [LuaMember("f37")]
    public double F37 { get; set; } = 37;

    [LuaMember("f38")]
    public double F38 { get; set; } = 38;

    [LuaMember("f39")]
    public double F39 { get; set; } = 39;

    [LuaMember("f40")]
    public double F40 { get; set; } = 40;

    [LuaMember("f41")]
    public double F41 { get; set; } = 41;

    [LuaMember("f42")]
    public double F42 { get; set; } = 42;

    [LuaMember("f43")]
    public double F43 { get; set; } = 43;

    [LuaMember("f44")]
    public double F44 { get; set; } = 44;

    [LuaMember("f45")]
    public double F45 { get; set; } = 45;

    [LuaMember("f46")]
    public double F46 { get; set; } = 46;

    [LuaMember("f47")]
    public double F47 { get; set; } = 47;

    [LuaMember("f48")]
    public double F48 { get; set; } = 48;

    [LuaMember("f49")]
    public double F49 { get; set; } = 49;

    [LuaMember("f50")]
    public double F50 { get; set; } = 50;

    [LuaMember("f51")]
    public double F51 { get; set; } = 51;

    [LuaMember("f52")]
    public double F52 { get; set; } = 52;

    [LuaMember("f53")]
    public double F53 { get; set; } = 53;

    [LuaMember("f54")]
    public double F54 { get; set; } = 54;

    [LuaMember("f55")]
    public double F55 { get; set; } = 55;

    [LuaMember("f56")]
    public double F56 { get; set; } = 56;

    [LuaMember("f57")]
    public double F57 { get; set; } = 57;

    [LuaMember("f58")]
    public double F58 { get; set; } = 58;

    [LuaMember("f59")]
    public double F59 { get; set; } = 59;

    [LuaMember("f60")]
    public double F60 { get; set; } = 60;

    [LuaMember("f61")]
    public double F61 { get; set; } = 61;

    [LuaMember("f62")]
    public double F62 { get; set; } = 62;

    [LuaMember("f63")]
    public double F63 { get; set; } = 63;

    [LuaMember("sum")]
    public double Sum() => F0 + F1 + F2 + F3 + F4 + F5 + F6 + F7 + F8 + F9 + F10 + F11 + F12 + F13 + F14 + F15 + F16 + F17 + F18 + F19 + F20 + F21 + F22 + F23 + F24 + F25 + F26 + F27 + F28 + F29 + F30 + F31 + F32 + F33 + F34 + F35 + F36 + F37 + F38 + F39 + F40 + F41 + F42 + F43 + F44 + F45 + F46 + F47 + F48 + F49 + F50 + F51 + F52 + F53 + F54 + F55 + F56 + F57 + F58 + F59 + F60 + F61 + F62 + F63;
}

[LuaObject(Dispatch = LuaDispatch.Frozen)]
public partial class Wide64Frozen
{
    [LuaMember("f0")]
    public double F0 { get; set; } = 0;

    [LuaMember("f1")]
    public double F1 { get; set; } = 1;

    [LuaMember("f2")]
    public double F2 { get; set; } = 2;

    [LuaMember("f3")]
    public double F3 { get; set; } = 3;

    [LuaMember("f4")]
    public double F4 { get; set; } = 4;

    [LuaMember("f5")]
    public double F5 { get; set; } = 5;

    [LuaMember("f6")]
    public double F6 { get; set; } = 6;

    [LuaMember("f7")]
    public double F7 { get; set; } = 7;

    [LuaMember("f8")]
    public double F8 { get; set; } = 8;

    [LuaMember("f9")]
    public double F9 { get; set; } = 9;

    [LuaMember("f10")]
    public double F10 { get; set; } = 10;

    [LuaMember("f11")]
    public double F11 { get; set; } = 11;

    [LuaMember("f12")]
    public double F12 { get; set; } = 12;

    [LuaMember("f13")]
    public double F13 { get; set; } = 13;

    [LuaMember("f14")]
    public double F14 { get; set; } = 14;

    [LuaMember("f15")]
    public double F15 { get; set; } = 15;

    [LuaMember("f16")]
    public double F16 { get; set; } = 16;

    [LuaMember("f17")]
    public double F17 { get; set; } = 17;

    [LuaMember("f18")]
    public double F18 { get; set; } = 18;

    [LuaMember("f19")]
    public double F19 { get; set; } = 19;

    [LuaMember("f20")]
    public double F20 { get; set; } = 20;

    [LuaMember("f21")]
    public double F21 { get; set; } = 21;

    [LuaMember("f22")]
    public double F22 { get; set; } = 22;

    [LuaMember("f23")]
    public double F23 { get; set; } = 23;

    [LuaMember("f24")]
    public double F24 { get; set; } = 24;

    [LuaMember("f25")]
    public double F25 { get; set; } = 25;

    [LuaMember("f26")]
    public double F26 { get; set; } = 26;

    [LuaMember("f27")]
    public double F27 { get; set; } = 27;

    [LuaMember("f28")]
    public double F28 { get; set; } = 28;

    [LuaMember("f29")]
    public double F29 { get; set; } = 29;

    [LuaMember("f30")]
    public double F30 { get; set; } = 30;

    [LuaMember("f31")]
    public double F31 { get; set; } = 31;

    [LuaMember("f32")]
    public double F32 { get; set; } = 32;

    [LuaMember("f33")]
    public double F33 { get; set; } = 33;

    [LuaMember("f34")]
    public double F34 { get; set; } = 34;

    [LuaMember("f35")]
    public double F35 { get; set; } = 35;

    [LuaMember("f36")]
    public double F36 { get; set; } = 36;

    [LuaMember("f37")]
    public double F37 { get; set; } = 37;

    [LuaMember("f38")]
    public double F38 { get; set; } = 38;

    [LuaMember("f39")]
    public double F39 { get; set; } = 39;

    [LuaMember("f40")]
    public double F40 { get; set; } = 40;

    [LuaMember("f41")]
    public double F41 { get; set; } = 41;

    [LuaMember("f42")]
    public double F42 { get; set; } = 42;

    [LuaMember("f43")]
    public double F43 { get; set; } = 43;

    [LuaMember("f44")]
    public double F44 { get; set; } = 44;

    [LuaMember("f45")]
    public double F45 { get; set; } = 45;

    [LuaMember("f46")]
    public double F46 { get; set; } = 46;

    [LuaMember("f47")]
    public double F47 { get; set; } = 47;

    [LuaMember("f48")]
    public double F48 { get; set; } = 48;

    [LuaMember("f49")]
    public double F49 { get; set; } = 49;

    [LuaMember("f50")]
    public double F50 { get; set; } = 50;

    [LuaMember("f51")]
    public double F51 { get; set; } = 51;

    [LuaMember("f52")]
    public double F52 { get; set; } = 52;

    [LuaMember("f53")]
    public double F53 { get; set; } = 53;

    [LuaMember("f54")]
    public double F54 { get; set; } = 54;

    [LuaMember("f55")]
    public double F55 { get; set; } = 55;

    [LuaMember("f56")]
    public double F56 { get; set; } = 56;

    [LuaMember("f57")]
    public double F57 { get; set; } = 57;

    [LuaMember("f58")]
    public double F58 { get; set; } = 58;

    [LuaMember("f59")]
    public double F59 { get; set; } = 59;

    [LuaMember("f60")]
    public double F60 { get; set; } = 60;

    [LuaMember("f61")]
    public double F61 { get; set; } = 61;

    [LuaMember("f62")]
    public double F62 { get; set; } = 62;

    [LuaMember("f63")]
    public double F63 { get; set; } = 63;

    [LuaMember("sum")]
    public double Sum() => F0 + F1 + F2 + F3 + F4 + F5 + F6 + F7 + F8 + F9 + F10 + F11 + F12 + F13 + F14 + F15 + F16 + F17 + F18 + F19 + F20 + F21 + F22 + F23 + F24 + F25 + F26 + F27 + F28 + F29 + F30 + F31 + F32 + F33 + F34 + F35 + F36 + F37 + F38 + F39 + F40 + F41 + F42 + F43 + F44 + F45 + F46 + F47 + F48 + F49 + F50 + F51 + F52 + F53 + F54 + F55 + F56 + F57 + F58 + F59 + F60 + F61 + F62 + F63;
}

[LuaObject(Dispatch = LuaDispatch.Interned)]
public partial class Wide64Interned
{
    [LuaMember("f0")]
    public double F0 { get; set; } = 0;

    [LuaMember("f1")]
    public double F1 { get; set; } = 1;

    [LuaMember("f2")]
    public double F2 { get; set; } = 2;

    [LuaMember("f3")]
    public double F3 { get; set; } = 3;

    [LuaMember("f4")]
    public double F4 { get; set; } = 4;

    [LuaMember("f5")]
    public double F5 { get; set; } = 5;

    [LuaMember("f6")]
    public double F6 { get; set; } = 6;

    [LuaMember("f7")]
    public double F7 { get; set; } = 7;

    [LuaMember("f8")]
    public double F8 { get; set; } = 8;

    [LuaMember("f9")]
    public double F9 { get; set; } = 9;

    [LuaMember("f10")]
    public double F10 { get; set; } = 10;

    [LuaMember("f11")]
    public double F11 { get; set; } = 11;

    [LuaMember("f12")]
    public double F12 { get; set; } = 12;

    [LuaMember("f13")]
    public double F13 { get; set; } = 13;

    [LuaMember("f14")]
    public double F14 { get; set; } = 14;

    [LuaMember("f15")]
    public double F15 { get; set; } = 15;

    [LuaMember("f16")]
    public double F16 { get; set; } = 16;

    [LuaMember("f17")]
    public double F17 { get; set; } = 17;

    [LuaMember("f18")]
    public double F18 { get; set; } = 18;

    [LuaMember("f19")]
    public double F19 { get; set; } = 19;

    [LuaMember("f20")]
    public double F20 { get; set; } = 20;

    [LuaMember("f21")]
    public double F21 { get; set; } = 21;

    [LuaMember("f22")]
    public double F22 { get; set; } = 22;

    [LuaMember("f23")]
    public double F23 { get; set; } = 23;

    [LuaMember("f24")]
    public double F24 { get; set; } = 24;

    [LuaMember("f25")]
    public double F25 { get; set; } = 25;

    [LuaMember("f26")]
    public double F26 { get; set; } = 26;

    [LuaMember("f27")]
    public double F27 { get; set; } = 27;

    [LuaMember("f28")]
    public double F28 { get; set; } = 28;

    [LuaMember("f29")]
    public double F29 { get; set; } = 29;

    [LuaMember("f30")]
    public double F30 { get; set; } = 30;

    [LuaMember("f31")]
    public double F31 { get; set; } = 31;

    [LuaMember("f32")]
    public double F32 { get; set; } = 32;

    [LuaMember("f33")]
    public double F33 { get; set; } = 33;

    [LuaMember("f34")]
    public double F34 { get; set; } = 34;

    [LuaMember("f35")]
    public double F35 { get; set; } = 35;

    [LuaMember("f36")]
    public double F36 { get; set; } = 36;

    [LuaMember("f37")]
    public double F37 { get; set; } = 37;

    [LuaMember("f38")]
    public double F38 { get; set; } = 38;

    [LuaMember("f39")]
    public double F39 { get; set; } = 39;

    [LuaMember("f40")]
    public double F40 { get; set; } = 40;

    [LuaMember("f41")]
    public double F41 { get; set; } = 41;

    [LuaMember("f42")]
    public double F42 { get; set; } = 42;

    [LuaMember("f43")]
    public double F43 { get; set; } = 43;

    [LuaMember("f44")]
    public double F44 { get; set; } = 44;

    [LuaMember("f45")]
    public double F45 { get; set; } = 45;

    [LuaMember("f46")]
    public double F46 { get; set; } = 46;

    [LuaMember("f47")]
    public double F47 { get; set; } = 47;

    [LuaMember("f48")]
    public double F48 { get; set; } = 48;

    [LuaMember("f49")]
    public double F49 { get; set; } = 49;

    [LuaMember("f50")]
    public double F50 { get; set; } = 50;

    [LuaMember("f51")]
    public double F51 { get; set; } = 51;

    [LuaMember("f52")]
    public double F52 { get; set; } = 52;

    [LuaMember("f53")]
    public double F53 { get; set; } = 53;

    [LuaMember("f54")]
    public double F54 { get; set; } = 54;

    [LuaMember("f55")]
    public double F55 { get; set; } = 55;

    [LuaMember("f56")]
    public double F56 { get; set; } = 56;

    [LuaMember("f57")]
    public double F57 { get; set; } = 57;

    [LuaMember("f58")]
    public double F58 { get; set; } = 58;

    [LuaMember("f59")]
    public double F59 { get; set; } = 59;

    [LuaMember("f60")]
    public double F60 { get; set; } = 60;

    [LuaMember("f61")]
    public double F61 { get; set; } = 61;

    [LuaMember("f62")]
    public double F62 { get; set; } = 62;

    [LuaMember("f63")]
    public double F63 { get; set; } = 63;

    [LuaMember("sum")]
    public double Sum() => F0 + F1 + F2 + F3 + F4 + F5 + F6 + F7 + F8 + F9 + F10 + F11 + F12 + F13 + F14 + F15 + F16 + F17 + F18 + F19 + F20 + F21 + F22 + F23 + F24 + F25 + F26 + F27 + F28 + F29 + F30 + F31 + F32 + F33 + F34 + F35 + F36 + F37 + F38 + F39 + F40 + F41 + F42 + F43 + F44 + F45 + F46 + F47 + F48 + F49 + F50 + F51 + F52 + F53 + F54 + F55 + F56 + F57 + F58 + F59 + F60 + F61 + F62 + F63;
}
