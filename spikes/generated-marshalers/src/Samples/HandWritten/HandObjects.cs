using Looah.Spikes.Interop;

namespace Looah.Spikes.Samples.HandWritten;

/// <summary>Hand-written userdata exposure for <see cref="Player"/> (task 3.3).</summary>
public static class HandPlayer
{
    private static readonly LuaFunction Heal = new("heal", CallHeal);
    private static readonly LuaFunction Greet = new("greet", CallGreet);
    private static LuaTable? _metatable;

    public static LuaTable Metatable => _metatable ??= Build();

    public static LuaValue ToLua(Player p) => p is null ? default : LuaValue.FromUserData(new LuaUserData(p, Metatable));

    public static bool TryFromLua(in LuaValue v, out Player p, ref MarshalError e)
    {
        if (v.TryGetUserData(out var u) && u.Target is Player player)
        {
            p = player;
            return true;
        }

        p = null!;
        return e.Mismatch("Player", v);
    }

    private static LuaTable Build()
    {
        var mt = new LuaTable();
        mt["__index"] = new LuaFunction("Player.__index", Index);
        mt["__newindex"] = new LuaFunction("Player.__newindex", NewIndex);
        mt["__tostring"] = new LuaFunction("Player.__tostring", (a, r) =>
        {
            r[0] = Player.Describe(Self(a));
            return 1;
        });
        mt["__eq"] = new LuaFunction("Player.__eq", (a, r) =>
        {
            r[0] = Player.SameName(Self(a), Arg(a, 1));
            return 1;
        });
        mt["__add"] = new LuaFunction("Player.__add", (a, r) =>
        {
            r[0] = ToLua(Player.Merge(Arg(a, 0), Arg(a, 1)));
            return 1;
        });
        mt["__len"] = new LuaFunction("Player.__len", (a, r) =>
        {
            r[0] = Player.NameLength(Self(a));
            return 1;
        });
        mt["__call"] = new LuaFunction("Player.__call", (a, r) =>
        {
            var e = default(MarshalError);
            if (a.Length < 2 || !LuaConvert.TryToString(a[1], out var msg, ref e)) throw new LuaRuntimeException("bad argument #1 to '__call': " + e);
            r[0] = Player.Shout(Self(a), msg);
            return 1;
        });
        return mt;
    }

    private static Player Self(ReadOnlySpan<LuaValue> a) =>
        a.Length > 0 && a[0].TryGetUserData(out var u) && u.Target is Player p ? p : throw new LuaRuntimeException("bad self: expected Player");

    private static Player Arg(ReadOnlySpan<LuaValue> a, int i)
    {
        var e = default(MarshalError);
        return a.Length > i && TryFromLua(a[i], out var p, ref e) ? p : throw new LuaRuntimeException($"bad argument #{i}: {e}");
    }

    private static int Index(ReadOnlySpan<LuaValue> a, Span<LuaValue> r)
    {
        var self = Self(a);
        if (!a[1].TryGetString(out var key))
        {
            r[0] = default;
            return 1;
        }

        r[0] = key switch
        {
            "name" => self.Name,
            "hp" => self.Health,
            "alive" => self.IsAlive,
            "heal" => Heal,
            "greet" => Greet,
            _ => default,
        };
        return 1;
    }

    private static int NewIndex(ReadOnlySpan<LuaValue> a, Span<LuaValue> r)
    {
        var self = Self(a);
        var e = default(MarshalError);
        a[1].TryGetString(out var key);
        switch (key)
        {
            case "name":
                if (!LuaConvert.TryToString(a[2], out var name, ref e)) throw new LuaRuntimeException("name: " + e);
                self.Name = name;
                return 0;
            case "hp":
                if (!LuaConvert.TryToDouble(a[2], out var hp, ref e)) throw new LuaRuntimeException("hp: " + e);
                self.Health = hp;
                return 0;
            default:
                throw new LuaRuntimeException($"cannot set '{a[1]}' on Player");
        }
    }

    private static int CallHeal(ReadOnlySpan<LuaValue> a, Span<LuaValue> r)
    {
        var self = Self(a);
        var e = default(MarshalError);
        switch (a.Length - 1)
        {
            case 1:
                if (!LuaConvert.TryToDouble(a[1], out var amount, ref e)) throw new LuaRuntimeException("bad argument #1 to 'heal': " + e);
                self.Heal(amount);
                return 0;
            case 2:
                if (!LuaConvert.TryToDouble(a[1], out var amount2, ref e)) throw new LuaRuntimeException("bad argument #1 to 'heal': " + e);
                if (!LuaConvert.TryToString(a[2], out var source, ref e)) throw new LuaRuntimeException("bad argument #2 to 'heal': " + e);
                self.Heal(amount2, source);
                return 0;
            default:
                throw new LuaRuntimeException("wrong number of arguments to 'heal'");
        }
    }

    private static int CallGreet(ReadOnlySpan<LuaValue> a, Span<LuaValue> r)
    {
        var self = Self(a);
        if (a.Length != 2) throw new LuaRuntimeException("wrong number of arguments to 'greet'");
        r[0] = self.Greet(Arg(a, 1));
        return 1;
    }
}

/// <summary>Hand-written userdata exposure for the foreign <see cref="Monster"/> type (task 3.3).</summary>
public static class HandMonster
{
    private static readonly LuaFunction Hit = new("hit", CallHit);
    private static readonly LuaFunction Taunt = new("taunt", CallTaunt);
    private static LuaTable? _metatable;

    public static LuaTable Metatable => _metatable ??= Build();

    public static LuaValue ToLua(Monster m) => m is null ? default : LuaValue.FromUserData(new LuaUserData(m, Metatable));

    private static LuaTable Build()
    {
        var mt = new LuaTable();
        mt["__index"] = new LuaFunction("Monster.__index", Index);
        mt["__newindex"] = new LuaFunction("Monster.__newindex", NewIndex);
        mt["__tostring"] = new LuaFunction("Monster.__tostring", (a, r) =>
        {
            r[0] = MonsterView.Describe(Self(a, 0));
            return 1;
        });
        mt["__eq"] = new LuaFunction("Monster.__eq", (a, r) =>
        {
            r[0] = MonsterView.SameSpecies(Self(a, 0), Self(a, 1));
            return 1;
        });
        mt["__lt"] = new LuaFunction("Monster.__lt", (a, r) =>
        {
            r[0] = MonsterView.Weaker(Self(a, 0), Self(a, 1));
            return 1;
        });
        mt["__sub"] = new LuaFunction("Monster.__sub", (a, r) =>
        {
            r[0] = MonsterView.HpDifference(Self(a, 0), Self(a, 1));
            return 1;
        });
        mt["__len"] = new LuaFunction("Monster.__len", (a, r) =>
        {
            r[0] = MonsterView.Length(Self(a, 0));
            return 1;
        });
        return mt;
    }

    private static Monster Self(ReadOnlySpan<LuaValue> a, int i) =>
        a.Length > i && a[i].TryGetUserData(out var u) && u.Target is Monster m ? m : throw new LuaRuntimeException("expected Monster");

    private static int Index(ReadOnlySpan<LuaValue> a, Span<LuaValue> r)
    {
        var self = Self(a, 0);
        a[1].TryGetString(out var key);
        r[0] = key switch
        {
            "species" => MonsterView.GetSpecies(self),
            "hp" => MonsterView.GetHp(self),
            "dead" => MonsterView.IsDead(self),
            "hit" => Hit,
            "taunt" => Taunt,
            _ => default,
        };
        return 1;
    }

    private static int NewIndex(ReadOnlySpan<LuaValue> a, Span<LuaValue> r)
    {
        var self = Self(a, 0);
        var e = default(MarshalError);
        if (a[1].TryGetString(out var key) && key == "hp")
        {
            if (!LuaConvert.TryToInt32(a[2], out var hp, ref e)) throw new LuaRuntimeException("hp: " + e);
            MonsterView.SetHp(self, hp);
            return 0;
        }

        throw new LuaRuntimeException($"cannot set '{a[1]}' on Monster");
    }

    private static int CallHit(ReadOnlySpan<LuaValue> a, Span<LuaValue> r)
    {
        var self = Self(a, 0);
        var e = default(MarshalError);
        switch (a.Length - 1)
        {
            case 1:
                if (!LuaConvert.TryToInt32(a[1], out var dmg, ref e)) throw new LuaRuntimeException("bad argument #1 to 'hit': " + e);
                MonsterView.Hit(self, dmg);
                return 0;
            case 2:
                if (!LuaConvert.TryToInt32(a[1], out var dmg2, ref e)) throw new LuaRuntimeException("bad argument #1 to 'hit': " + e);
                if (!LuaConvert.TryToDouble(a[2], out var mult, ref e)) throw new LuaRuntimeException("bad argument #2 to 'hit': " + e);
                MonsterView.Hit(self, dmg2, mult);
                return 0;
            default:
                throw new LuaRuntimeException("wrong number of arguments to 'hit'");
        }
    }

    private static int CallTaunt(ReadOnlySpan<LuaValue> a, Span<LuaValue> r)
    {
        var self = Self(a, 0);
        if (a.Length != 2) throw new LuaRuntimeException("wrong number of arguments to 'taunt'");
        if (a[1].TryGetString(out var word))
        {
            r[0] = MonsterView.Taunt(self, word);
            return 1;
        }

        if (a[1].TryGetNumber(out var volume))
        {
            r[0] = MonsterView.Taunt(self, volume);
            return 1;
        }

        throw new LuaRuntimeException("bad argument #1 to 'taunt': expected string or number");
    }
}
