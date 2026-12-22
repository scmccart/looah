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

    /// <summary>FNV-1a over the bytes: fixed, so the front end's tables behave the same in every process.</summary>
    public static int Hash(ReadOnlySpan<byte> bytes)
    {
        var h = 2166136261u;
        foreach (var b in bytes)
        {
            h = (h ^ b) * 16777619u;
        }

        return (int)h;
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
        var chars = new char[bytes.Length];   // never more chars than bytes
        var n = 0;
        var i = 0;
        while (i < bytes.Length)
        {
            var b = bytes[i];
            var length = b < 0x80 ? 1 : Utf8SequenceLength(bytes.Slice(i));
            if (length == 0)
            {
                chars[n++] = (char)(0xDC00 | b);
                i++;
                continue;
            }

            int cp = length switch
            {
                1 => b,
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

        return new string(chars, 0, n);
    }

    /// <summary>The bytes of a name made by <see cref="DecodeName"/>, or of an ASCII name such as <c>(for index)</c>.</summary>
    public static byte[] NameBytes(string name)
    {
        var ascii = true;
        foreach (var ch in name)
        {
            if (ch >= 0x80)
            {
                ascii = false;
                break;
            }
        }

        if (ascii)
        {
            var simple = new byte[name.Length];
            for (var i = 0; i < name.Length; i++)
            {
                simple[i] = (byte)name[i];
            }

            return simple;
        }

        var result = new List<byte>(name.Length * 3);
        for (var i = 0; i < name.Length; i++)
        {
            int cp = name[i];
            if (cp is >= 0xD800 and < 0xDC00 && i + 1 < name.Length && name[i + 1] is >= '\uDC00' and <= '\uDFFF')
            {
                cp = 0x10000 + ((cp - 0xD800) << 10) + (name[++i] - 0xDC00);
            }
            else if (cp is >= 0xDC80 and <= 0xDCFF)
            {
                result.Add((byte)(cp & 0xFF));   // a byte that wasn't valid UTF-8
                continue;
            }

            if (cp < 0x80)
            {
                result.Add((byte)cp);
            }
            else if (cp < 0x800)
            {
                result.Add((byte)(0xC0 | (cp >> 6)));
                result.Add((byte)(0x80 | (cp & 0x3F)));
            }
            else if (cp < 0x10000)
            {
                result.Add((byte)(0xE0 | (cp >> 12)));
                result.Add((byte)(0x80 | ((cp >> 6) & 0x3F)));
                result.Add((byte)(0x80 | (cp & 0x3F)));
            }
            else
            {
                result.Add((byte)(0xF0 | (cp >> 18)));
                result.Add((byte)(0x80 | ((cp >> 12) & 0x3F)));
                result.Add((byte)(0x80 | ((cp >> 6) & 0x3F)));
                result.Add((byte)(0x80 | (cp & 0x3F)));
            }
        }

        return [.. result];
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
