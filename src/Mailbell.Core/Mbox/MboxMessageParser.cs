// SPDX-FileCopyrightText: 2026 Younes BENMOUSSA <younes.benmoussa@bit-crafts.com>
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Buffers;
using System.Buffers.Text;
using System.Globalization;
using System.Text;
using Core.Results;
using Mailbell.Core.Model;

namespace Mailbell.Core.Mbox;

public static class MboxMessageParser
{
    public const int MaxHeaders = 512;

    public const int MaxHeaderLineBytes = 64 * 1024;

    public const int MaxMultipartParts = 128;

    public const int MaxAttachments = 64;

    private const int MaxMultipartDepth = 3;

    public static ParsedMessage Parse(string sourcePath, RawMessage raw, ReadOnlySpan<byte> content)
    {
        var result = TryParse(sourcePath, raw, content);
        if (result.TryGetValue(out var parsed))
        {
            return parsed;
        }

        throw new InvalidOperationException(result.Error.Message);
    }

    public static Result<ParsedMessage> TryParse(string sourcePath, RawMessage raw, ReadOnlySpan<byte> content)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourcePath);
        ArgumentNullException.ThrowIfNull(raw);

        var headers = ParseHeaders(content, out var bodyStart, out var headerError);
        if (headerError is not null)
        {
            return Result<ParsedMessage>.Failure(headerError);
        }

        var body = bodyStart >= content.Length ? ReadOnlySpan<byte>.Empty : content[bodyStart..];
        var parts = new ParsedParts();
        var totalParts = 0;
        if (!TryParsePart(headers, body, 0, parts, ref totalParts, out var partError))
        {
            return Result<ParsedMessage>.Failure(partError!);
        }

        var messageIdHeader = HeaderValue(headers, "Message-Id");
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
            bodyText = parts.Plain.Contains(">From ", StringComparison.Ordinal)
                ? UnescapeFromLines(parts.Plain)
                : parts.Plain;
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

        var normalizedBody = NormalizeBody(bodyText);
        var resolvedFrom = from.Length == 0 ? "Unknown sender" : from;
        var resolvedTo = to.Length == 0 ? "Undisclosed recipients" : to;
        var resolvedSubject = subject.Length == 0 ? "(no subject)" : subject;
        var messageId = MessageIdentity.ComputeParsed(
            sourcePath,
            messageIdHeader,
            resolvedFrom,
            resolvedTo,
            resolvedSubject,
            dateText,
            normalizedBody,
            0);

        return Result<ParsedMessage>.Success(new ParsedMessage(
            messageId,
            resolvedFrom,
            resolvedTo,
            resolvedSubject,
            date,
            normalizedBody,
            parts.Attachments,
            htmlConverted,
            raw.Length,
            dateText,
            messageIdHeader));
    }

    private static string NormalizeBody(string text)
    {
        if (text.IndexOf('\r') < 0)
        {
            var end = text.Length;
            while (end > 0 && char.IsWhiteSpace(text[end - 1]))
            {
                end--;
            }

            return end == text.Length ? text : text[..end];
        }

        return text
            .Replace("\r\n", "\n", StringComparison.Ordinal)
            .Replace('\r', '\n')
            .TrimEnd();
    }

    private static Dictionary<string, string> ParseHeaders(
        ReadOnlySpan<byte> content,
        out int bodyStart,
        out CoreError? error)
    {
        error = null;
        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var index = 0;
        var lineCount = 0;
        string? currentName = null;
        var currentValue = new StringBuilder();

        while (index < content.Length)
        {
            var newline = content[index..].IndexOf((byte)'\n');
            var lineEnd = newline < 0 ? content.Length : index + newline;
            var lineLength = lineEnd - index;
            if (lineLength > 0 && content[lineEnd - 1] == (byte)'\r')
            {
                lineLength--;
            }

            var next = newline < 0 ? content.Length : lineEnd + 1;
            if (lineLength == 0)
            {
                Commit(headers, currentName, currentValue);
                bodyStart = next;
                return headers;
            }

            lineCount++;
            if (lineCount > MaxHeaders || lineLength > MaxHeaderLineBytes)
            {
                bodyStart = content.Length;
                error = new CoreError(
                    MailboxErrorCodes.MessageMalformed,
                    "The message headers exceed the parser limit and were skipped.");
                return headers;
            }

            var line = Encoding.Latin1.GetString(content.Slice(index, lineLength));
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
        var normalized = text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');
        var lines = normalized.Split('\n');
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

    private static bool TryParsePart(
        Dictionary<string, string> headers,
        ReadOnlySpan<byte> body,
        int depth,
        ParsedParts parts,
        ref int totalParts,
        out CoreError? error)
    {
        error = null;
        var contentType = HeaderValue(headers, "Content-Type");
        var (mediaType, parameters) = ParseMediaType(contentType);
        var disposition = HeaderValue(headers, "Content-Disposition");
        var (dispositionType, dispositionParameters) = ParseMediaType(disposition);
        var fileName = Parameter(dispositionParameters, "filename") ?? Parameter(parameters, "name");

        if (string.Equals(dispositionType, "attachment", StringComparison.OrdinalIgnoreCase))
        {
            return TryAddAttachment(parts, fileName, mediaType, out error);
        }

        if (mediaType.StartsWith("multipart/", StringComparison.OrdinalIgnoreCase) && depth < MaxMultipartDepth)
        {
            var boundary = Parameter(parameters, "boundary");
            if (string.IsNullOrEmpty(boundary))
            {
                return true;
            }

            var ranges = new List<(int Start, int Length)>();
            if (!TrySplitMultipart(body, boundary, ranges, ref totalParts, out error))
            {
                return false;
            }

            foreach (var range in ranges)
            {
                var part = body.Slice(range.Start, range.Length);
                var partHeaders = ParseHeaders(part, out var partBodyStart, out var headerError);
                if (headerError is not null)
                {
                    error = headerError;
                    return false;
                }

                var partBody = partBodyStart >= part.Length ? ReadOnlySpan<byte>.Empty : part[partBodyStart..];
                if (!TryParsePart(partHeaders, partBody, depth + 1, parts, ref totalParts, out error))
                {
                    return false;
                }
            }

            return true;
        }

        var transferEncoding = HeaderValue(headers, "Content-Transfer-Encoding");
        var decoded = DecodeBody(body, transferEncoding, out var owned);
        var charset = Parameter(parameters, "charset");
        var text = TextDecoder.Decode(decoded, charset);
        _ = owned;

        if (string.Equals(mediaType, "text/html", StringComparison.OrdinalIgnoreCase))
        {
            parts.Html ??= text;
            return true;
        }

        if (mediaType.Length == 0 ||
            mediaType.StartsWith("text/", StringComparison.OrdinalIgnoreCase))
        {
            if (mediaType.StartsWith("text/", StringComparison.OrdinalIgnoreCase) &&
                !mediaType.Equals("text/plain", StringComparison.OrdinalIgnoreCase) &&
                fileName is not null)
            {
                return TryAddAttachment(parts, fileName, mediaType, out error);
            }

            parts.Plain ??= text;
            return true;
        }

        return TryAddAttachment(parts, fileName, mediaType, out error);
    }

    private static bool TryAddAttachment(
        ParsedParts parts,
        string? fileName,
        string mediaType,
        out CoreError? error)
    {
        error = null;
        if (parts.Attachments.Count >= MaxAttachments)
        {
            error = new CoreError(
                MailboxErrorCodes.MessageMalformed,
                "The message has too many attachments and was skipped.");
            return false;
        }

        var name = string.IsNullOrWhiteSpace(fileName)
            ? string.IsNullOrWhiteSpace(mediaType) ? "attachment" : mediaType
            : fileName;
        parts.Attachments.Add(name);
        return true;
    }

    private static ReadOnlySpan<byte> DecodeBody(
        ReadOnlySpan<byte> body,
        string transferEncoding,
        out byte[]? owned)
    {
        owned = null;
        if (string.Equals(transferEncoding, "base64", StringComparison.OrdinalIgnoreCase))
        {
            return DecodeBase64(body, out owned);
        }

        if (string.Equals(transferEncoding, "quoted-printable", StringComparison.OrdinalIgnoreCase))
        {
            return DecodeQuotedPrintable(body, out owned);
        }

        return body;
    }

    private static ReadOnlySpan<byte> DecodeBase64(ReadOnlySpan<byte> body, out byte[]? owned)
    {
        owned = null;
        var rented = ArrayPool<byte>.Shared.Rent(Math.Max(body.Length, 1));
        try
        {
            var count = 0;
            foreach (var value in body)
            {
                if (!char.IsWhiteSpace((char)value))
                {
                    rented[count++] = value;
                }
            }

            var decoded = new byte[Base64.GetMaxDecodedFromUtf8Length(count)];
            var status = Base64.DecodeFromUtf8(
                rented.AsSpan(0, count),
                decoded,
                out var consumed,
                out var written,
                isFinalBlock: true);
            if (status != OperationStatus.Done || consumed != count)
            {
                return body;
            }

            owned = written == decoded.Length ? decoded : decoded[..written];
            return owned;
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(rented);
        }
    }

    private static ReadOnlySpan<byte> DecodeQuotedPrintable(ReadOnlySpan<byte> body, out byte[]? owned)
    {
        owned = null;
        if (body.IndexOf((byte)'=') < 0)
        {
            return body;
        }

        var output = new byte[body.Length];
        var written = 0;
        for (var index = 0; index < body.Length; index++)
        {
            var value = body[index];
            if (value != (byte)'=')
            {
                output[written++] = value;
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
                    output[written++] = (byte)((high << 4) | low);
                    index += 2;
                    continue;
                }
            }

            output[written++] = value;
        }

        owned = output[..written];
        return owned;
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

    private static bool TrySplitMultipart(
        ReadOnlySpan<byte> body,
        string boundary,
        List<(int Start, int Length)> parts,
        ref int totalParts,
        out CoreError? error)
    {
        error = null;
        var marker = Encoding.UTF8.GetBytes(string.Concat("--", boundary));
        var index = 0;
        var partStart = -1;
        var finished = false;

        while (index < body.Length && !finished)
        {
            var newline = body[index..].IndexOf((byte)'\n');
            var lineEnd = newline < 0 ? body.Length : index + newline;
            var lineLength = lineEnd - index;
            if (lineLength > 0 && body[lineEnd - 1] == (byte)'\r')
            {
                lineLength--;
            }

            var next = newline < 0 ? body.Length : lineEnd + 1;
            if (lineLength >= marker.Length &&
                body.Slice(index, marker.Length).SequenceEqual(marker))
            {
                var rest = body.Slice(index + marker.Length, lineLength - marker.Length);
                var isClosing = rest.Length >= 2 && rest[0] == (byte)'-' && rest[1] == (byte)'-';
                if (partStart >= 0)
                {
                    if (totalParts >= MaxMultipartParts)
                    {
                        error = new CoreError(
                            MailboxErrorCodes.MessageMalformed,
                            "The multipart message exceeds the part limit and was skipped.");
                        return false;
                    }

                    parts.Add((partStart, index - partStart));
                    totalParts++;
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

        return true;
    }

    private sealed class ParsedParts
    {
        public string? Plain { get; set; }

        public string? Html { get; set; }

        public List<string> Attachments { get; } = [];
    }
}
