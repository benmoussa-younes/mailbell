// SPDX-FileCopyrightText: 2026 Younes BENMOUSSA <younes.benmoussa@bit-crafts.com>
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Buffers;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace Mailbell.Core.Mbox;

public static class MessageIdentity
{
    public static string Compute(string sourcePath, string canonicalContent) =>
        Compute(sourcePath, canonicalContent, 0);

    public static string Compute(string sourcePath, string canonicalContent, int occurrence)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourcePath);
        ArgumentNullException.ThrowIfNull(canonicalContent);
        ArgumentOutOfRangeException.ThrowIfNegative(occurrence);

        var canonical = occurrence == 0
            ? canonicalContent
            : string.Concat(
                canonicalContent,
                "\n#occurrence=",
                occurrence.ToString(CultureInfo.InvariantCulture));
        var pathBytes = Encoding.UTF8.GetBytes(sourcePath);
        var contentBytes = Encoding.UTF8.GetBytes(canonical);
        var buffer = new byte[pathBytes.Length + 1 + contentBytes.Length];
        pathBytes.CopyTo(buffer, 0);
        buffer[pathBytes.Length] = 0;
        contentBytes.CopyTo(buffer, pathBytes.Length + 1);
        var hash = SHA256.HashData(buffer);
        return Convert.ToHexStringLower(hash.AsSpan(0, 16));
    }

    public static string ComputeParsed(
        string sourcePath,
        string? messageIdHeader,
        string from,
        string to,
        string subject,
        string date,
        string body,
        int occurrence)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourcePath);
        ValidateFields(from, to, subject, date, body, occurrence);

        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        Append(hash, sourcePath);
        hash.AppendData([0]);
        AppendCanonical(hash, messageIdHeader, from, to, subject, date, body);
        AppendOccurrence(hash, occurrence);
        var digest = hash.GetHashAndReset();
        return Convert.ToHexStringLower(digest.AsSpan(0, 16));
    }

    public static string ComputeMaildir(
        string folderRoot,
        string uniqueName,
        string? messageIdHeader,
        string from,
        string to,
        string subject,
        string date,
        string body,
        int occurrence)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(folderRoot);
        ArgumentException.ThrowIfNullOrWhiteSpace(uniqueName);
        ValidateFields(from, to, subject, date, body, occurrence);

        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        Append(hash, "maildir");
        hash.AppendData([0]);
        Append(hash, folderRoot);
        hash.AppendData([0]);
        Append(hash, uniqueName);
        hash.AppendData([0]);
        AppendCanonical(hash, messageIdHeader, from, to, subject, date, body);
        AppendOccurrence(hash, occurrence);
        var digest = hash.GetHashAndReset();
        return Convert.ToHexStringLower(digest.AsSpan(0, 16));
    }

    public static string Canonical(
        string? messageIdHeader,
        string from,
        string to,
        string subject,
        string date,
        string body)
    {
        if (!string.IsNullOrWhiteSpace(messageIdHeader))
        {
            return string.Concat("mid:", messageIdHeader.Trim());
        }

        return string.Concat("hdr:", from, "\n", to, "\n", subject, "\n", date, "\n", body);
    }

    private static void ValidateFields(
        string from,
        string to,
        string subject,
        string date,
        string body,
        int occurrence)
    {
        ArgumentNullException.ThrowIfNull(from);
        ArgumentNullException.ThrowIfNull(to);
        ArgumentNullException.ThrowIfNull(subject);
        ArgumentNullException.ThrowIfNull(date);
        ArgumentNullException.ThrowIfNull(body);
        ArgumentOutOfRangeException.ThrowIfNegative(occurrence);
    }

    private static void AppendCanonical(
        IncrementalHash hash,
        string? messageIdHeader,
        string from,
        string to,
        string subject,
        string date,
        string body)
    {
        if (!string.IsNullOrWhiteSpace(messageIdHeader))
        {
            Append(hash, "mid:");
            Append(hash, messageIdHeader.Trim());
            return;
        }

        Append(hash, "hdr:");
        Append(hash, from);
        Append(hash, "\n");
        Append(hash, to);
        Append(hash, "\n");
        Append(hash, subject);
        Append(hash, "\n");
        Append(hash, date);
        Append(hash, "\n");
        Append(hash, body);
    }

    private static void AppendOccurrence(IncrementalHash hash, int occurrence)
    {
        if (occurrence <= 0)
        {
            return;
        }

        Append(hash, "\n#occurrence=");
        Append(hash, occurrence.ToString(CultureInfo.InvariantCulture));
    }

    private static void Append(IncrementalHash hash, string value)
    {
        if (value.Length == 0)
        {
            return;
        }

        var remaining = value.AsSpan();
        var encoder = Encoding.UTF8.GetEncoder();
        var rented = ArrayPool<byte>.Shared.Rent(4096);
        try
        {
            while (true)
            {
                var flush = remaining.Length == 0;
                encoder.Convert(remaining, rented, flush, out var charsUsed, out var bytesUsed, out _);
                if (bytesUsed > 0)
                {
                    hash.AppendData(rented.AsSpan(0, bytesUsed));
                }

                remaining = remaining[charsUsed..];
                if (flush)
                {
                    break;
                }
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(rented);
        }
    }
}
