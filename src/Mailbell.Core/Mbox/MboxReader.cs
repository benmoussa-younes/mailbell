// SPDX-FileCopyrightText: 2026 Younes BENMOUSSA <younes.benmoussa@bit-crafts.com>
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Text;

namespace Mailbell.Core.Mbox;

public static class MboxReader
{
    private static readonly byte[] FromPrefix = "From "u8.ToArray();

    public static IReadOnlyList<RawMessage> Split(byte[] data) => [.. Enumerate(data)];

    public static IEnumerable<RawMessage> Enumerate(byte[] data)
    {
        ArgumentNullException.ThrowIfNull(data);

        var index = 0;
        var currentSeparatorStart = -1;
        var currentContentStart = -1;
        var currentEnvelope = string.Empty;
        var lineStart = 0;
        var previousBlank = true;

        while (lineStart < data.Length)
        {
            var newline = Array.IndexOf(data, (byte)'\n', lineStart);
            var rawEnd = newline < 0 ? data.Length : newline;
            var lineLength = rawEnd - lineStart;
            var checkLength = lineLength > 0 && data[rawEnd - 1] == (byte)'\r' ? lineLength - 1 : lineLength;
            var isSeparator = previousBlank &&
                checkLength >= FromPrefix.Length &&
                data.AsSpan(lineStart, FromPrefix.Length).SequenceEqual(FromPrefix);
            var nextLineStart = newline < 0 ? data.Length : newline + 1;

            if (isSeparator)
            {
                if (currentContentStart >= 0)
                {
                    yield return new RawMessage(
                        index++,
                        currentContentStart,
                        lineStart - currentContentStart,
                        currentEnvelope);
                }

                currentSeparatorStart = lineStart;
                currentContentStart = nextLineStart;
                currentEnvelope = Encoding.Latin1.GetString(data, lineStart, checkLength);
            }

            previousBlank = checkLength == 0;
            lineStart = nextLineStart;

            if (newline < 0)
            {
                break;
            }
        }

        if (currentContentStart >= 0 && currentContentStart <= data.Length)
        {
            yield return new RawMessage(
                index,
                currentContentStart,
                data.Length - currentContentStart,
                currentEnvelope);
        }
        else if (currentSeparatorStart < 0 && data.Length > 0)
        {
            yield return new RawMessage(0, 0, data.Length, string.Empty);
        }
    }
}
