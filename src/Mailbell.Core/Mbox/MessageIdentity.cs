// SPDX-FileCopyrightText: 2026 Younes BENMOUSSA <younes.benmoussa@bit-crafts.com>
// SPDX-License-Identifier: GPL-3.0-or-later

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
}
