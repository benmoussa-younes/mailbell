// SPDX-FileCopyrightText: 2026 Younes BENMOUSSA <younes.benmoussa@bit-crafts.com>
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Globalization;
using Mailbell.Core.State;

namespace Mailbell.App.Cli;

internal readonly record struct CliSelector(bool IsNumber, int Number, string Text)
{
    private const int MaxNumberDigits = 6;

    internal static bool TryParse(string token, out CliSelector selector)
    {
        selector = default;
        if (string.IsNullOrWhiteSpace(token) ||
            token.Length > MailState.MaxIdLength ||
            token.Any(char.IsWhiteSpace))
        {
            return false;
        }

        if (token.Length <= MaxNumberDigits && token.All(char.IsAsciiDigit))
        {
            if (!int.TryParse(token, NumberStyles.None, CultureInfo.InvariantCulture, out var number) ||
                number <= 0)
            {
                return false;
            }

            selector = new CliSelector(true, number, token);
            return true;
        }

        if (!token.All(char.IsAsciiHexDigit))
        {
            return false;
        }

        selector = new CliSelector(false, 0, token);
        return true;
    }
}
