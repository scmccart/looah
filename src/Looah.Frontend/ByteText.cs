using System.Text;

namespace Looah.Frontend;

/// <summary>Turns bytes into text for listings and messages, without depending on culture.</summary>
internal static class ByteText
{
    /// <summary>Escapes bytes as <c>luac -l</c> prints a string constant, without the quotes.</summary>
    public static string Escape(ReadOnlySpan<byte> bytes)
    {
        var sb = new StringBuilder(bytes.Length + 2);
        foreach (var b in bytes)
        {
            switch (b)
            {
                case (byte)'"': sb.Append("\\\""); break;
                case (byte)'\\': sb.Append("\\\\"); break;
                case 7: sb.Append("\\a"); break;
                case 8: sb.Append("\\b"); break;
                case 12: sb.Append("\\f"); break;
                case 10: sb.Append("\\n"); break;
                case 13: sb.Append("\\r"); break;
                case 9: sb.Append("\\t"); break;
                case 11: sb.Append("\\v"); break;
                default:
                    if (b is >= 0x20 and < 0x7F)
                    {
                        sb.Append((char)b);
                    }
                    else
                    {
                        sb.Append('\\').Append(((int)b).ToString("D3", System.Globalization.CultureInfo.InvariantCulture));
                    }

                    break;
            }
        }

        return sb.ToString();
    }

    /// <summary>Encodes text as UTF-8.</summary>
    public static byte[] Utf8(string text) => Encoding.UTF8.GetBytes(text);

    /// <summary>The bytes as C's <c>%s</c> sees them: up to the first zero byte.</summary>
    public static ReadOnlySpan<byte> CString(ReadOnlySpan<byte> bytes)
    {
        var end = bytes.IndexOf((byte)0);
        return end < 0 ? bytes : bytes.Slice(0, end);
    }

    /// <summary>
    /// A hash for the front end's own lookups, and for the runtime's <c>KeyedHash</c>. It must decide nothing that the
    /// output shows. In the runtime it is keyed by .NET's per-process secret, since a script can name its variables to
    /// collide under any fixed hash (D-082). In the generators, whose input is the developer's own, it is
    /// FNV-1a: netstandard2.0 can't hash a span with the secret.
    /// </summary>
    public static int Hash(ReadOnlySpan<byte> bytes)
    {
#if NET
        // The odd last byte joins by addition: for one length and one prefix, different last bytes give different hashes.
        var keyed = string.GetHashCode(System.Runtime.InteropServices.MemoryMarshal.Cast<byte, char>(bytes));
        return (bytes.Length & 1) == 0 ? keyed : (keyed * 31) + bytes[^1] + 1;
#else
        var h = 2166136261u;
        foreach (var b in bytes)
        {
            h = (h ^ b) * 16777619u;
        }

        return (int)h;
#endif
    }

    /// <summary>The same for a number, with 0 and -0 alike.</summary>
    public static int Hash(double number)
    {
        number += 0.0;
#if NET
        return Hash(System.Runtime.InteropServices.MemoryMarshal.AsBytes(new ReadOnlySpan<double>(in number)));
#else
        return number.GetHashCode();
#endif
    }

    /// <summary>Decodes UTF-8, replacing invalid sequences.</summary>
    public static string FromUtf8(ReadOnlySpan<byte> bytes) => Encoding.UTF8.GetString(bytes.ToArray());

    // Names are bytes (any byte from 128 to 255 is a name character, as in LuaJIT), but the IR carries them as strings.
    // A name's string is its UTF-8 decoding, so the runtime, which encodes strings as UTF-8, shows a UTF-8 name as
    // written; a byte that isn't part of valid UTF-8 becomes the lone low surrogate U+DC80..U+DCFF, which valid UTF-8
    // never decodes to. So the mapping is one to one and NameBytes gives back the exact bytes.

    /// <summary>The string for a name's bytes: their UTF-8 decoding, with each byte outside valid UTF-8 kept as U+DCxx.</summary>
    public static string DecodeName(ReadOnlySpan<byte> bytes)
    {
        // Never more chars than bytes.
        var chars = bytes.Length <= 256 ? stackalloc char[256] : new char[bytes.Length];
        var n = 0;
        var i = 0;
        while (i < bytes.Length)
        {
            var b = bytes[i];
            if (b < 0x80)
            {
                chars[n++] = (char)b;
                i++;
                continue;
            }

            var length = Utf8SequenceLength(bytes.Slice(i));
            if (length == 0)
            {
                chars[n++] = (char)(0xDC00 | b);
                i++;
                continue;
            }

            int cp = length switch
            {
                2 => ((b & 0x1F) << 6) | (bytes[i + 1] & 0x3F),
                3 => ((b & 0x0F) << 12) | ((bytes[i + 1] & 0x3F) << 6) | (bytes[i + 2] & 0x3F),
                _ => ((b & 0x07) << 18) | ((bytes[i + 1] & 0x3F) << 12) | ((bytes[i + 2] & 0x3F) << 6) | (bytes[i + 3] & 0x3F),
            };
            if (cp >= 0x10000)
            {
                cp -= 0x10000;
                chars[n++] = (char)(0xD800 + (cp >> 10));
                chars[n++] = (char)(0xDC00 + (cp & 0x3FF));
            }
            else
            {
                chars[n++] = (char)cp;
            }

            i += length;
        }

        return chars.Slice(0, n).ToString();
    }

    /// <summary>The bytes of a name made by <see cref="DecodeName"/>, or of an ASCII name such as <c>(for index)</c>.</summary>
    public static byte[] NameBytes(string name)
    {
        var ascii = true;
        foreach (var ch in name)
        {
            ascii &= ch < 0x80;
        }

        if (ascii)
        {
            return Utf8(name);
        }

        Span<byte> encoded = stackalloc byte[4];
        var length = 0;
        for (var i = 0; i < name.Length;)
        {
            length += EncodeNext(name, ref i, encoded);
        }

        var result = new byte[length];
        var at = 0;
        for (var i = 0; i < name.Length;)
        {
            var n = EncodeNext(name, ref i, encoded);
            encoded.Slice(0, n).CopyTo(result.AsSpan(at));
            at += n;
        }

        return result;
    }

    // Writes the bytes of the character of a name at i, moves i past it, and returns how many there are.
    private static int EncodeNext(string name, ref int i, Span<byte> destination)
    {
        int cp = name[i++];
        if (cp is >= 0xDC80 and <= 0xDCFF)
        {
            destination[0] = (byte)(cp & 0xFF);   // a byte that wasn't valid UTF-8
            return 1;
        }

        if (cp is >= 0xD800 and < 0xDC00 && i < name.Length && name[i] is >= '\uDC00' and <= '\uDFFF')
        {
            cp = 0x10000 + ((cp - 0xD800) << 10) + (name[i++] - 0xDC00);
        }

        return EncodeUtf8(cp, destination);
    }

    /// <summary>Writes a code point's UTF-8 bytes, at most four, and returns how many there are.</summary>
    public static int EncodeUtf8(int cp, Span<byte> destination)
    {
        if (cp < 0x80)
        {
            destination[0] = (byte)cp;
            return 1;
        }

        // Continuation bytes hold six bits each, from the last back; the first byte holds the rest under its length mark.
        var length = cp < 0x800 ? 2 : cp < 0x10000 ? 3 : 4;
        for (var i = length - 1; i > 0; i--)
        {
            destination[i] = (byte)(0x80 | (cp & 0x3F));
            cp >>= 6;
        }

        destination[0] = (byte)((0xF00 >> length) & 0xFF | cp);
        return length;
    }

    // The length of the well-formed UTF-8 sequence at the start of bytes (Unicode table 3-7), or 0 if there is none:
    // no overlong forms, no surrogates, nothing above U+10FFFF.
    private static int Utf8SequenceLength(ReadOnlySpan<byte> bytes)
    {
        static bool Continuation(ReadOnlySpan<byte> s, int i, int low = 0x80, int high = 0xBF) =>
            i < s.Length && s[i] >= low && s[i] <= high;

        var b = bytes[0];
        return b switch
        {
            >= 0xC2 and <= 0xDF => Continuation(bytes, 1) ? 2 : 0,
            0xE0 => Continuation(bytes, 1, 0xA0) && Continuation(bytes, 2) ? 3 : 0,
            0xED => Continuation(bytes, 1, 0x80, 0x9F) && Continuation(bytes, 2) ? 3 : 0,
            >= 0xE1 and <= 0xEF => Continuation(bytes, 1) && Continuation(bytes, 2) ? 3 : 0,
            0xF0 => Continuation(bytes, 1, 0x90) && Continuation(bytes, 2) && Continuation(bytes, 3) ? 4 : 0,
            >= 0xF1 and <= 0xF3 => Continuation(bytes, 1) && Continuation(bytes, 2) && Continuation(bytes, 3) ? 4 : 0,
            0xF4 => Continuation(bytes, 1, 0x80, 0x8F) && Continuation(bytes, 2) && Continuation(bytes, 3) ? 4 : 0,
            _ => 0,
        };
    }
}
