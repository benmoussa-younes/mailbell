// SPDX-FileCopyrightText: 2026 Younes BENMOUSSA <younes.benmoussa@bit-crafts.com>
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Text;

namespace Mailbell.Core.Model;

public static class MailPreview
{
    public const int DefaultLength = 160;

    public static string Summarize(string body, int maxLength = DefaultLength)
    {
        ArgumentNullException.ThrowIfNull(body);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxLength);

        var builder = new StringBuilder(Math.Min(body.Length, maxLength + 16));
        var pendingSpace = false;
        foreach (var character in body)
        {
            if (char.IsWhiteSpace(character))
            {
                pendingSpace = builder.Length > 0;
                continue;
            }

            if (pendingSpace && builder.Length < maxLength)
            {
                builder.Append(' ');
            }

            pendingSpace = false;

            if (builder.Length >= maxLength)
            {
                break;
            }

            builder.Append(character);
        }

        return builder.ToString().Trim();
    }
}
