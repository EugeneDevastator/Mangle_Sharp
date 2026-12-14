using System.Buffers;
using System.Text;

namespace Mangle.Ast;

/// <summary>Escaping and unescaping of Mangle string and byte-string literals.</summary>
public static class Serde
{
    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    /// <summary>
    /// Returns a Mangle source representation of a string. In string mode,
    /// Unicode characters are escaped as \u{...}; in bytes mode, non-ASCII
    /// bytes are escaped as \xHH.
    /// </summary>
    public static string Escape(string str, bool isBytes)
    {
        byte[] bytes;
        if (isBytes)
        {
            bytes = Encoding.Latin1.GetBytes(str);
        }
        else
        {
            try
            {
                bytes = StrictUtf8.GetBytes(str);
            }
            catch (EncoderFallbackException e)
            {
                throw new MangleException("invalid UTF-8 encoding", e);
            }
        }
        var sb = new StringBuilder(bytes.Length + 8);
        int i = 0;
        while (i < bytes.Length)
        {
            byte c = bytes[i];
            if (c < 0x80)
            {
                switch (c)
                {
                    case (byte)'\'':
                        sb.Append(isBytes ? "\\x27" : "\\'");
                        break;
                    case (byte)'"':
                        sb.Append(isBytes ? "\\x22" : "\\\"");
                        break;
                    case (byte)'\n':
                        sb.Append(isBytes ? "\\x0a" : "\\n");
                        break;
                    case (byte)'\t':
                        sb.Append(isBytes ? "\\x09" : "\\t");
                        break;
                    case (byte)'\\':
                        sb.Append(isBytes ? "\\x5c" : "\\\\");
                        break;
                    default:
                        sb.Append((char)c);
                        break;
                }
                i++;
                continue;
            }

            if (isBytes)
            {
                sb.Append("\\x").Append(HexDigit(c >> 4)).Append(HexDigit(c & 0xf));
                i++;
                continue;
            }

            OperationStatus status = Rune.DecodeFromUtf8(bytes.AsSpan(i), out Rune rune, out int consumed);
            if (status != OperationStatus.Done)
            {
                throw new MangleException("invalid UTF-8 encoding");
            }
            i += consumed;
            sb.Append("\\u{");
            // Exactly six hex digits, as in the Go implementation.
            for (int j = 2; j >= 0; j--)
            {
                byte b = (byte)((rune.Value >> (j << 3)) & 0xff);
                sb.Append(HexDigit(b >> 4)).Append(HexDigit(b & 0xf));
            }
            sb.Append('}');
        }
        return sb.ToString();
    }

    /// <summary>Unescapes a Mangle string or byte-string literal body.</summary>
    public static string Unescape(string s, bool isBytes)
    {
        if (!isBytes)
        {
            s = s.Replace("\r\n", "\n", StringComparison.Ordinal).Replace("\r", "\n", StringComparison.Ordinal);
        }

        byte[] bytes;
        try
        {
            // Source text is Unicode; its UTF-8 bytes are the bytes of a
            // byte-string literal. Byte escapes add raw bytes afterwards.
            bytes = StrictUtf8.GetBytes(s);
        }
        catch (EncoderFallbackException e)
        {
            throw new MangleException("invalid UTF-8 encoding", e);
        }
        if (Array.IndexOf(bytes, (byte)'\\') < 0)
        {
            return isBytes ? Encoding.Latin1.GetString(bytes) : Encoding.UTF8.GetString(bytes);
        }

        var output = new List<byte>(bytes.Length * 3 / 2);
        int i = 0;
        while (i < bytes.Length)
        {
            byte c = bytes[i];
            if (c >= 0x80)
            {
                OperationStatus status = Rune.DecodeFromUtf8(bytes.AsSpan(i), out Rune rune, out int consumed);
                if (status != OperationStatus.Done)
                {
                    rune = Rune.ReplacementChar;
                    consumed = 1;
                }
                AppendRune(output, rune);
                i += consumed;
                continue;
            }
            if (c != (byte)'\\')
            {
                output.Add(c);
                i++;
                continue;
            }

            i++;
            if (i >= bytes.Length)
            {
                throw new MangleException("unable to unescape string, found '\\' as last character");
            }
            byte esc = bytes[i];
            i++;
            switch (esc)
            {
                case (byte)'\n':
                    output.Add((byte)'\n');
                    break;
                case (byte)'n':
                    output.Add((byte)'\n');
                    break;
                case (byte)'t':
                    output.Add((byte)'\t');
                    break;
                case (byte)'\\':
                    output.Add((byte)'\\');
                    break;
                case (byte)'\'':
                    output.Add((byte)'\'');
                    break;
                case (byte)'"':
                    output.Add((byte)'"');
                    break;
                case (byte)'`':
                    output.Add((byte)'`');
                    break;
                case (byte)'x':
                {
                    if (i + 2 > bytes.Length)
                    {
                        throw new MangleException("unable to unescape string");
                    }
                    int hi = Unhex(bytes[i]);
                    int lo = Unhex(bytes[i + 1]);
                    if (hi < 0 || lo < 0)
                    {
                        throw new MangleException("unable to unescape string");
                    }
                    int v = (hi << 4) | lo;
                    if (!isBytes && v >= 0x80)
                    {
                        throw new MangleException($"unable to unescape string: byte escape not in [0x00..0x7F]: {v:x}");
                    }
                    output.Add((byte)v);
                    i += 2;
                    break;
                }
                case (byte)'u':
                {
                    if (i >= bytes.Length || bytes[i] != (byte)'{')
                    {
                        throw new MangleException("unable to unescape string");
                    }
                    int j = i + 1;
                    int value = 0;
                    int digits = 0;
                    while (j < bytes.Length && bytes[j] != (byte)'}' && digits <= 7)
                    {
                        int x = Unhex(bytes[j]);
                        if (x < 0)
                        {
                            throw new MangleException("unable to unescape string");
                        }
                        value = (value << 4) | x;
                        j++;
                        digits++;
                    }
                    if (j >= bytes.Length || bytes[j] != (byte)'}')
                    {
                        throw new MangleException("unable to unescape string");
                    }
                    if (value > 0x10FFFF)
                    {
                        throw new MangleException("unable to unescape string");
                    }
                    AppendRune(output, new Rune(value));
                    i = j + 1;
                    break;
                }
                default:
                    throw new MangleException("unable to unescape string");
            }
        }

        return isBytes ? Encoding.Latin1.GetString(output.ToArray()) : Encoding.UTF8.GetString(output.ToArray());
    }

    /// <summary>Like <see cref="Unescape"/> but returns false on malformed input.</summary>
    public static bool TryUnescape(string s, bool isBytes, out string result)
    {
        try
        {
            result = Unescape(s, isBytes);
            return true;
        }
        catch (MangleException)
        {
            result = string.Empty;
            return false;
        }
    }

    private static void AppendRune(List<byte> output, Rune rune)
    {
        Span<byte> buf = stackalloc byte[4];
        int n = rune.EncodeToUtf8(buf);
        for (int k = 0; k < n; k++)
        {
            output.Add(buf[k]);
        }
    }

    private static char HexDigit(int nibble) =>
        (char)(nibble < 10 ? '0' + nibble : 'a' - 10 + nibble);

    private static int Unhex(byte b)
    {
        if (b >= (byte)'0' && b <= (byte)'9')
        {
            return b - '0';
        }
        if (b >= (byte)'a' && b <= (byte)'f')
        {
            return b - 'a' + 10;
        }
        if (b >= (byte)'A' && b <= (byte)'F')
        {
            return b - 'A' + 10;
        }
        return -1;
    }
}
