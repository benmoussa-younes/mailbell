// SPDX-FileCopyrightText: 2026 Younes BENMOUSSA <younes.benmoussa@bit-crafts.com>
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Text;

namespace Mailbell.Core.Mbox;

public static class HtmlTextConverter
{
    private const int MaxEntityLength = 12;

    public static string Convert(string html)
    {
        ArgumentNullException.ThrowIfNull(html);

        var builder = new StringBuilder(html.Length);
        var index = 0;
        while (index < html.Length)
        {
            var character = html[index];
            if (character == '<')
            {
                index = HandleTag(html, index, builder);
                continue;
            }

            if (character == '&')
            {
                if (TryDecodeEntity(html, index, out var decoded, out var consumed))
                {
                    builder.Append(decoded);
                    index += consumed;
                    continue;
                }
            }

            builder.Append(character);
            index++;
        }

        return Normalize(builder.ToString());
    }

    private static int HandleTag(string html, int start, StringBuilder builder)
    {
        if (html.AsSpan(start).StartsWith("<!--", StringComparison.Ordinal))
        {
            var commentEnd = html.IndexOf("-->", start + 4, StringComparison.Ordinal);
            return commentEnd < 0 ? html.Length : commentEnd + 3;
        }

        var end = html.IndexOf('>', start + 1);
        if (end < 0)
        {
            return html.Length;
        }

        var tag = html.AsSpan(start + 1, end - start - 1).Trim();
        if (tag.IsEmpty)
        {
            return end + 1;
        }

        var closing = tag[0] == '/';
        var nameStart = closing ? 1 : 0;
        var nameEnd = nameStart;
        while (nameEnd < tag.Length && !char.IsWhiteSpace(tag[nameEnd]) && tag[nameEnd] != '/')
        {
            nameEnd++;
        }

        var name = tag[nameStart..nameEnd];
        if (name.IsEmpty)
        {
            return end + 1;
        }

        if (!closing && IsSkippedElement(name))
        {
            var closingTag = string.Concat("</", name.ToString(), ">");
            var closingIndex = html.IndexOf(closingTag, end + 1, StringComparison.OrdinalIgnoreCase);
            if (closingIndex < 0)
            {
                return html.Length;
            }

            var closingEnd = html.IndexOf('>', closingIndex);
            return closingEnd < 0 ? html.Length : closingEnd + 1;
        }

        if (IsLineBreak(name, closing))
        {
            builder.Append('\n');
        }
        else if (string.Equals(name.ToString(), "li", StringComparison.OrdinalIgnoreCase) && !closing)
        {
            builder.Append("\n- ");
        }

        return end + 1;
    }

    private static bool IsSkippedElement(ReadOnlySpan<char> name) =>
        name.Equals("script", StringComparison.OrdinalIgnoreCase) ||
        name.Equals("style", StringComparison.OrdinalIgnoreCase) ||
        name.Equals("head", StringComparison.OrdinalIgnoreCase);

    private static bool IsLineBreak(ReadOnlySpan<char> name, bool closing) =>
        (string.Equals(name.ToString(), "br", StringComparison.OrdinalIgnoreCase)) ||
        (closing && IsBlockElement(name));

    private static bool IsBlockElement(ReadOnlySpan<char> name) =>
        name.Equals("p", StringComparison.OrdinalIgnoreCase) ||
        name.Equals("div", StringComparison.OrdinalIgnoreCase) ||
        name.Equals("tr", StringComparison.OrdinalIgnoreCase) ||
        name.Equals("li", StringComparison.OrdinalIgnoreCase) ||
        name.Equals("table", StringComparison.OrdinalIgnoreCase) ||
        name.Equals("blockquote", StringComparison.OrdinalIgnoreCase) ||
        name.Equals("h1", StringComparison.OrdinalIgnoreCase) ||
        name.Equals("h2", StringComparison.OrdinalIgnoreCase) ||
        name.Equals("h3", StringComparison.OrdinalIgnoreCase) ||
        name.Equals("h4", StringComparison.OrdinalIgnoreCase) ||
        name.Equals("ul", StringComparison.OrdinalIgnoreCase) ||
        name.Equals("ol", StringComparison.OrdinalIgnoreCase);

    private static bool TryDecodeEntity(string html, int start, out string decoded, out int consumed)
    {
        decoded = string.Empty;
        consumed = 0;

        var limit = Math.Min(html.Length, start + MaxEntityLength);
        var end = html.IndexOf(';', start + 1, limit - start - 1);
        if (end < 0)
        {
            return false;
        }

        var name = html.AsSpan(start + 1, end - start - 1);
        if (name.SequenceEqual("amp"))
        {
            decoded = "&";
        }
        else if (name.SequenceEqual("lt"))
        {
            decoded = "<";
        }
        else if (name.SequenceEqual("gt"))
        {
            decoded = ">";
        }
        else if (name.SequenceEqual("quot"))
        {
            decoded = "\"";
        }
        else if (name.SequenceEqual("apos") || name.SequenceEqual("#39"))
        {
            decoded = "'";
        }
        else if (name.SequenceEqual("nbsp"))
        {
            decoded = " ";
        }
        else if (name.Length > 1 && name[0] == '#')
        {
            var isHex = name.Length > 2 && (name[1] == 'x' || name[1] == 'X');
            var digits = isHex ? name[2..] : name[1..];
            if (!TryParseCodePoint(digits, isHex ? 16 : 10, out var codePoint))
            {
                return false;
            }

            decoded = char.ConvertFromUtf32(codePoint);
        }
        else
        {
            return false;
        }

        consumed = end - start + 1;
        return true;
    }

    private static bool TryParseCodePoint(ReadOnlySpan<char> digits, int radix, out int codePoint)
    {
        codePoint = 0;
        if (digits.IsEmpty)
        {
            return false;
        }

        foreach (var digit in digits)
        {
            var value = TextDecoder.HexValue(digit);
            if (radix == 10)
            {
                if (digit is < '0' or > '9')
                {
                    return false;
                }

                value = digit - '0';
            }

            if (value < 0 || value >= radix)
            {
                return false;
            }

            codePoint = (codePoint * radix) + value;
            if (codePoint > 0x10FFFF)
            {
                return false;
            }
        }

        return codePoint is not (>= 0xD800 and <= 0xDFFF) && (codePoint != 0);
    }

    private static string Normalize(string text)
    {
        var normalized = text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');
        var lines = normalized.Split('\n');
        var builder = new StringBuilder(normalized.Length);
        var blankRun = 0;
        foreach (var raw in lines)
        {
            var line = raw.TrimEnd();
            if (line.Length == 0)
            {
                blankRun++;
                if (blankRun > 1)
                {
                    continue;
                }
            }
            else
            {
                blankRun = 0;
            }

            if (builder.Length > 0)
            {
                builder.Append('\n');
            }

            builder.Append(line);
        }

        return builder.ToString().Trim();
    }
}
