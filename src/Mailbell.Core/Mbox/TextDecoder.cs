// SPDX-FileCopyrightText: 2026 Younes BENMOUSSA <younes.benmoussa@bit-crafts.com>
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Text;

namespace Mailbell.Core.Mbox;

public static class TextDecoder
{
    public static string Decode(ReadOnlySpan<byte> bytes, string? charset)
    {
        if (IsLatin1(charset))
        {
            return Encoding.Latin1.GetString(bytes);
        }

        return Encoding.UTF8.GetString(bytes);
    }

    public static string DecodeEncodedWords(string value)
    {
        ArgumentNullException.ThrowIfNull(value);

        if (!value.Contains("=?", StringComparison.Ordinal))
        {
            return value;
        }

        var builder = new StringBuilder(value.Length);
        var index = 0;
        while (index < value.Length)
        {
            var start = value.IndexOf("=?", index, StringComparison.Ordinal);
            if (start < 0)
            {
                builder.Append(value, index, value.Length - index);
                break;
            }

            if (start > index)
            {
                builder.Append(value, index, start - index);
            }

            if (!TryDecodeWord(value, start, out var decoded, out var end))
            {
                builder.Append("=?");
                index = start + 2;
                continue;
            }

            builder.Append(decoded);
            index = end;

            while (index < value.Length && char.IsWhiteSpace(value[index]))
            {
                var lookahead = index;
                while (lookahead < value.Length && char.IsWhiteSpace(value[lookahead]))
                {
                    lookahead++;
                }

                if (lookahead + 1 < value.Length &&
                    value[lookahead] == '=' && value[lookahead + 1] == '?')
                {
                    index = lookahead;
                    break;
                }

                break;
            }
        }

        return builder.ToString();
    }

    private static bool TryDecodeWord(string value, int start, out string decoded, out int end)
    {
        decoded = string.Empty;
        end = start;

        var charsetEnd = value.IndexOf('?', start + 2);
        if (charsetEnd < 0 || charsetEnd + 4 >= value.Length)
        {
            return false;
        }

        var encoding = value[charsetEnd + 1];
        if (value[charsetEnd + 2] != '?')
        {
            return false;
        }

        var terminator = value.IndexOf("?=", charsetEnd + 3, StringComparison.Ordinal);
        if (terminator < 0)
        {
            return false;
        }

        var charset = value.Substring(start + 2, charsetEnd - start - 2);
        var payload = value.Substring(charsetEnd + 3, terminator - charsetEnd - 3);
        var bytes = encoding switch
        {
            'B' or 'b' => DecodeBase64(payload),
            'Q' or 'q' => DecodeQuotedWord(payload),
            _ => null,
        };

        if (bytes is null)
        {
            return false;
        }

        decoded = Decode(bytes, charset);
        end = terminator + 2;
        return true;
    }

    private static byte[]? DecodeBase64(string payload)
    {
        try
        {
            return Convert.FromBase64String(payload);
        }
        catch (FormatException)
        {
            return null;
        }
    }

    private static byte[] DecodeQuotedWord(string payload)
    {
        var bytes = new List<byte>(payload.Length);
        for (var index = 0; index < payload.Length; index++)
        {
            var character = payload[index];
            if (character == '_')
            {
                bytes.Add((byte)' ');
                continue;
            }

            if (character == '=' && index + 2 < payload.Length)
            {
                var high = HexValue(payload[index + 1]);
                var low = HexValue(payload[index + 2]);
                if (high >= 0 && low >= 0)
                {
                    bytes.Add((byte)((high << 4) | low));
                    index += 2;
                    continue;
                }
            }

            bytes.Add((byte)character);
        }

        return [.. bytes];
    }

    internal static int HexValue(char character) => character switch
    {
        >= '0' and <= '9' => character - '0',
        >= 'a' and <= 'f' => character - 'a' + 10,
        >= 'A' and <= 'F' => character - 'A' + 10,
        _ => -1,
    };

    private static bool IsLatin1(string? charset) =>
        string.Equals(charset, "iso-8859-1", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(charset, "latin1", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(charset, "latin-1", StringComparison.OrdinalIgnoreCase);
}
