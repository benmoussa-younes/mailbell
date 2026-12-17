// SPDX-FileCopyrightText: 2026 Younes BENMOUSSA <younes.benmoussa@bit-crafts.com>
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Globalization;
using System.Text;

namespace Mailbell.Core.Mbox;

public static class MboxMessageParser
{
    private const int MaxMultipartDepth = 3;

    public static ParsedMessage Parse(string sourcePath, RawMessage raw, ReadOnlySpan<byte> content)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourcePath);
        ArgumentNullException.ThrowIfNull(raw);

        var bytes = content.ToArray();
        var headers = ParseHeaders(bytes, out var bodyStart);
        var body = bodyStart >= bytes.Length ? [] : bytes[bodyStart..];
        var parts = new ParsedParts();
        ParsePart(headers, body, 0, parts);

        var from = HeaderValue(headers, "From");
        if (from.Length == 0)
        {
            from = EnvelopeSender(raw.EnvelopeLine);
        }

        var to = HeaderValue(headers, "To");
        var subject = HeaderValue(headers, "Subject");
        var dateText = HeaderValue(headers, "Date");
        DateTimeOffset? date = TryParseDate(dateText);

        var htmlConverted = false;
        string bodyText;
        if (parts.Plain is not null && !string.IsNullOrWhiteSpace(parts.Plain))
        {
            bodyText = UnescapeFromLines(parts.Plain);
        }
        else if (parts.Html is not null)
        {
            bodyText = HtmlTextConverter.Convert(parts.Html);
            htmlConverted = true;
        }
        else
        {
            bodyText = "(no text content)";
        }

        var normalizedBody = bodyText
            .Replace("\r\n", "\n", StringComparison.Ordinal)
            .Replace('\r', '\n')
            .TrimEnd();
        var resolvedFrom = from.Length == 0 ? "Unknown sender" : from;
        var resolvedTo = to.Length == 0 ? "Undisclosed recipients" : to;
        var resolvedSubject = subject.Length == 0 ? "(no subject)" : subject;
        var canonicalKey = MessageIdentity.Canonical(
            HeaderValue(headers, "Message-Id"),
            resolvedFrom,
            resolvedTo,
            resolvedSubject,
            dateText,
            normalizedBody);
        var messageId = MessageIdentity.Compute(sourcePath, canonicalKey);

        return new ParsedMessage(
            messageId,
            canonicalKey,
            resolvedFrom,
            resolvedTo,
            resolvedSubject,
            date,
            normalizedBody,
            parts.Attachments,
            htmlConverted,
            raw.Length);
    }

    private static Dictionary<string, string> ParseHeaders(byte[] content, out int bodyStart)
    {
        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var index = 0;
        string? currentName = null;
        var currentValue = new StringBuilder();

        while (index < content.Length)
        {
            var newline = Array.IndexOf(content, (byte)'\n', index);
            var lineEnd = newline < 0 ? content.Length : newline;
            var lineLength = lineEnd - index;
            if (lineLength > 0 && content[lineEnd - 1] == (byte)'\r')
            {
                lineLength--;
            }

            var next = newline < 0 ? content.Length : newline + 1;
            if (lineLength == 0)
            {
                Commit(headers, currentName, currentValue);
                bodyStart = next;
                return headers;
            }

            var line = Encoding.Latin1.GetString(content, index, lineLength);
            if (line[0] is ' ' or '\t')
            {
                if (currentName is not null)
                {
                    currentValue.Append(' ').Append(line.Trim());
                }
            }
            else
            {
                Commit(headers, currentName, currentValue);
                var colon = line.IndexOf(':', StringComparison.Ordinal);
                if (colon > 0)
                {
                    currentName = line[..colon].Trim();
                    currentValue.Clear();
                    currentValue.Append(line[(colon + 1)..].Trim());
                }
                else
                {
                    currentName = null;
                    currentValue.Clear();
                }
            }

            index = next;
            if (newline < 0)
            {
                break;
            }
        }

        Commit(headers, currentName, currentValue);
        bodyStart = content.Length;
        return headers;
    }

    private static void Commit(
        Dictionary<string, string> headers,
        string? name,
        StringBuilder value)
    {
        if (name is null || name.Length == 0)
        {
            return;
        }

        headers.TryAdd(name, value.ToString());
    }

    private static string HeaderValue(Dictionary<string, string> headers, string name)
    {
        return headers.TryGetValue(name, out var value)
            ? TextDecoder.DecodeEncodedWords(value).Trim()
            : string.Empty;
    }

    private static DateTimeOffset? TryParseDate(string value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        if (DateTimeOffset.TryParse(
                value,
                CultureInfo.InvariantCulture,
                DateTimeStyles.AllowWhiteSpaces,
                out var parsed))
        {
            return parsed;
        }

        var comma = value.IndexOf(',', StringComparison.Ordinal);
        if (comma >= 0 && comma + 1 < value.Length &&
            DateTimeOffset.TryParse(
                value[(comma + 1)..].Trim(),
                CultureInfo.InvariantCulture,
                DateTimeStyles.AllowWhiteSpaces,
                out parsed))
        {
            return parsed;
        }

        return null;
    }

    private static string UnescapeFromLines(string text)
    {
        var lines = text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n').Split('\n');
        for (var index = 0; index < lines.Length; index++)
        {
            var line = lines[index];
            if (line.Length > 0 && line[0] == '>')
            {
                var cursor = 0;
                while (cursor < line.Length && line[cursor] == '>')
                {
                    cursor++;
                }

                if (line.AsSpan(cursor).StartsWith("From ", StringComparison.Ordinal))
                {
                    lines[index] = line[1..];
                }
            }
        }

        return string.Join('\n', lines);
    }

    private static string EnvelopeSender(string envelope)
    {
        if (envelope.StartsWith("From ", StringComparison.Ordinal))
        {
            var start = 5;
            var end = start;
            while (end < envelope.Length && !char.IsWhiteSpace(envelope[end]))
            {
                end++;
            }

            return envelope[start..end];
        }

        return string.Empty;
    }

    private static void ParsePart(
        Dictionary<string, string> headers,
        byte[] body,
        int depth,
        ParsedParts parts)
    {
        var contentType = HeaderValue(headers, "Content-Type");
        var (mediaType, parameters) = ParseMediaType(contentType);
        var disposition = HeaderValue(headers, "Content-Disposition");
        var (dispositionType, dispositionParameters) = ParseMediaType(disposition);
        var fileName = Parameter(dispositionParameters, "filename") ?? Parameter(parameters, "name");

        if (string.Equals(dispositionType, "attachment", StringComparison.OrdinalIgnoreCase))
        {
            AddAttachment(parts, fileName, mediaType);
            return;
        }

        if (mediaType.StartsWith("multipart/", StringComparison.OrdinalIgnoreCase) && depth < MaxMultipartDepth)
        {
            var boundary = Parameter(parameters, "boundary");
            if (string.IsNullOrEmpty(boundary))
            {
                return;
            }

            foreach (var part in SplitMultipart(body, boundary))
            {
                var partHeaders = ParseHeaders(part, out var partBodyStart);
                var partBody = partBodyStart >= part.Length ? [] : part[partBodyStart..];
                ParsePart(partHeaders, partBody, depth + 1, parts);
            }

            return;
        }

        var transferEncoding = HeaderValue(headers, "Content-Transfer-Encoding");
        var decoded = DecodeBody(body, transferEncoding);
        var charset = Parameter(parameters, "charset");
        var text = TextDecoder.Decode(decoded, charset);

        if (string.Equals(mediaType, "text/html", StringComparison.OrdinalIgnoreCase))
        {
            parts.Html ??= text;
            return;
        }

        if (mediaType.Length == 0 ||
            mediaType.StartsWith("text/", StringComparison.OrdinalIgnoreCase))
        {
            if (mediaType.StartsWith("text/", StringComparison.OrdinalIgnoreCase) &&
                !mediaType.Equals("text/plain", StringComparison.OrdinalIgnoreCase) &&
                fileName is not null)
            {
                AddAttachment(parts, fileName, mediaType);
                return;
            }

            parts.Plain ??= text;
            return;
        }

        AddAttachment(parts, fileName, mediaType);
    }

    private static void AddAttachment(ParsedParts parts, string? fileName, string mediaType)
    {
        var name = string.IsNullOrWhiteSpace(fileName)
            ? string.IsNullOrWhiteSpace(mediaType) ? "attachment" : mediaType
            : fileName;
        parts.Attachments.Add(name);
    }

    private static byte[] DecodeBody(byte[] body, string transferEncoding)
    {
        if (string.Equals(transferEncoding, "base64", StringComparison.OrdinalIgnoreCase))
        {
            var builder = new StringBuilder(body.Length);
            foreach (var value in body)
            {
                if (!char.IsWhiteSpace((char)value))
                {
                    builder.Append((char)value);
                }
            }

            try
            {
                return Convert.FromBase64String(builder.ToString());
            }
            catch (FormatException)
            {
                return body;
            }
        }

        if (string.Equals(transferEncoding, "quoted-printable", StringComparison.OrdinalIgnoreCase))
        {
            return DecodeQuotedPrintable(body);
        }

        return body;
    }

    private static byte[] DecodeQuotedPrintable(byte[] body)
    {
        var output = new List<byte>(body.Length);
        for (var index = 0; index < body.Length; index++)
        {
            var value = body[index];
            if (value != (byte)'=')
            {
                output.Add(value);
                continue;
            }

            if (index + 2 < body.Length && body[index + 1] == (byte)'\r' && body[index + 2] == (byte)'\n')
            {
                index += 2;
                continue;
            }

            if (index + 1 < body.Length && body[index + 1] == (byte)'\n')
            {
                index += 1;
                continue;
            }

            if (index + 2 < body.Length)
            {
                var high = TextDecoder.HexValue((char)body[index + 1]);
                var low = TextDecoder.HexValue((char)body[index + 2]);
                if (high >= 0 && low >= 0)
                {
                    output.Add((byte)((high << 4) | low));
                    index += 2;
                    continue;
                }
            }

            output.Add(value);
        }

        return [.. output];
    }

    private static (string MediaType, Dictionary<string, string> Parameters) ParseMediaType(string value)
    {
        var parameters = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrWhiteSpace(value))
        {
            return (string.Empty, parameters);
        }

        var segments = SplitParameters(value);
        if (segments.Count == 0)
        {
            return (string.Empty, parameters);
        }

        var mediaType = segments[0].Trim();
        for (var index = 1; index < segments.Count; index++)
        {
            var segment = segments[index];
            var equals = segment.IndexOf('=', StringComparison.Ordinal);
            if (equals <= 0)
            {
                continue;
            }

            var name = segment[..equals].Trim();
            var parameterValue = segment[(equals + 1)..].Trim();
            if (parameterValue.Length >= 2 && parameterValue[0] == '"' && parameterValue[^1] == '"')
            {
                parameterValue = parameterValue[1..^1].Replace("\\\"", "\"", StringComparison.Ordinal);
            }

            parameters.TryAdd(name, parameterValue);
        }

        return (mediaType, parameters);
    }

    private static List<string> SplitParameters(string value)
    {
        var segments = new List<string>();
        var builder = new StringBuilder();
        var inQuotes = false;
        foreach (var character in value)
        {
            if (character == '"')
            {
                inQuotes = !inQuotes;
                builder.Append(character);
                continue;
            }

            if (character == ';' && !inQuotes)
            {
                segments.Add(builder.ToString());
                builder.Clear();
                continue;
            }

            builder.Append(character);
        }

        segments.Add(builder.ToString());
        return segments;
    }

    private static string? Parameter(Dictionary<string, string> parameters, string name)
    {
        return parameters.TryGetValue(name, out var value) ? value : null;
    }

    private static List<byte[]> SplitMultipart(byte[] body, string boundary)
    {
        var parts = new List<byte[]>();
        var marker = Encoding.UTF8.GetBytes(string.Concat("--", boundary));
        var index = 0;
        var partStart = -1;
        var finished = false;

        while (index < body.Length && !finished)
        {
            var newline = Array.IndexOf(body, (byte)'\n', index);
            var lineEnd = newline < 0 ? body.Length : newline;
            var lineLength = lineEnd - index;
            if (lineLength > 0 && body[lineEnd - 1] == (byte)'\r')
            {
                lineLength--;
            }

            var next = newline < 0 ? body.Length : newline + 1;
            if (lineLength >= marker.Length &&
                body.AsSpan(index, marker.Length).SequenceEqual(marker))
            {
                var rest = body.AsSpan(index + marker.Length, lineLength - marker.Length);
                var isClosing = rest.Length >= 2 && rest[0] == (byte)'-' && rest[1] == (byte)'-';
                if (partStart >= 0)
                {
                    parts.Add(body[partStart..index]);
                }

                if (isClosing)
                {
                    finished = true;
                }
                else
                {
                    partStart = next;
                }
            }

            index = next;
            if (newline < 0)
            {
                break;
            }
        }

        return parts;
    }

    private sealed class ParsedParts
    {
        public string? Plain { get; set; }

        public string? Html { get; set; }

        public List<string> Attachments { get; } = [];
    }
}
