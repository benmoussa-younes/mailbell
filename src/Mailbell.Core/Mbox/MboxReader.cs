// SPDX-FileCopyrightText: 2026 Younes BENMOUSSA <younes.benmoussa@bit-crafts.com>
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Text;
using Core.Results;
using Mailbell.Core.Model;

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

    public static IReadOnlyList<RawMessage> Tail(byte[] data, int maxMessages, out int totalMessages)
    {
        ArgumentNullException.ThrowIfNull(data);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxMessages);

        var ring = new (int Index, int Offset, int Length, int EnvelopeOffset, int EnvelopeLength)[maxMessages];
        var count = 0;
        var next = 0;
        var total = 0;

        void Add(int messageIndex, int offset, int length, int envelopeOffset, int envelopeLength)
        {
            ring[next] = (messageIndex, offset, length, envelopeOffset, envelopeLength);
            next = (next + 1) % maxMessages;
            if (count < maxMessages)
            {
                count++;
            }

            total++;
        }

        var index = 0;
        var currentSeparatorStart = -1;
        var currentContentStart = -1;
        var currentEnvelopeOffset = -1;
        var currentEnvelopeLength = -1;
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
                    Add(index++, currentContentStart, lineStart - currentContentStart, currentEnvelopeOffset, currentEnvelopeLength);
                }

                currentSeparatorStart = lineStart;
                currentContentStart = nextLineStart;
                currentEnvelopeOffset = lineStart;
                currentEnvelopeLength = checkLength;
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
            Add(index, currentContentStart, data.Length - currentContentStart, currentEnvelopeOffset, currentEnvelopeLength);
        }
        else if (currentSeparatorStart < 0 && data.Length > 0)
        {
            Add(0, 0, data.Length, -1, -1);
        }

        totalMessages = total;
        var result = new List<RawMessage>(count);
        var oldest = count < maxMessages ? 0 : next;
        for (var position = 0; position < count; position++)
        {
            var slot = ring[(oldest + position) % maxMessages];
            var envelope = slot.EnvelopeLength < 0
                ? string.Empty
                : Encoding.Latin1.GetString(data, slot.EnvelopeOffset, slot.EnvelopeLength);
            result.Add(new RawMessage(slot.Index, slot.Offset, slot.Length, envelope));
        }

        return result;
    }

    public static Result<IReadOnlyList<RawMessage>> TailStream(
        long sourceSize,
        long maxSourceBytes,
        int maxMessages,
        int chunkBytes,
        Func<long, int, Result<byte[]>> readSlice,
        out int totalMessages)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(sourceSize);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxMessages);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(chunkBytes);
        ArgumentNullException.ThrowIfNull(readSlice);

        totalMessages = 0;
        if (sourceSize == 0)
        {
            return Result<IReadOnlyList<RawMessage>>.Success([]);
        }

        if (sourceSize > maxSourceBytes || sourceSize > int.MaxValue)
        {
            return Result<IReadOnlyList<RawMessage>>.Failure(new CoreError(
                MailboxErrorCodes.SourceTooLarge,
                "The source is above the size limit and was skipped."));
        }

        var size = (int)sourceSize;
        var scanner = new StreamTailScanner(maxMessages);
        for (var offset = 0; offset < size;)
        {
            var requested = Math.Min(chunkBytes, size - offset);
            var read = readSlice(offset, requested);
            if (read.IsFailure)
            {
                return Result<IReadOnlyList<RawMessage>>.Failure(read.Error);
            }

            if (read.Value.Length != requested)
            {
                return Result<IReadOnlyList<RawMessage>>.Failure(new CoreError(
                    MailboxErrorCodes.SourceUnreadable,
                    "The source changed while reading."));
            }

            scanner.Append(offset, read.Value);
            offset += requested;
        }

        scanner.Finish(size);
        totalMessages = scanner.TotalMessages;
        return Result<IReadOnlyList<RawMessage>>.Success(scanner.Messages());
    }

    private sealed class StreamTailScanner
    {
        private const int MaxEnvelopeBytes = 1024;

        private readonly int _maxMessages;
        private readonly (int Index, int Offset, int Length, string Envelope)[] _ring;
        private readonly byte[] _prefix = new byte[5];
        private readonly byte[] _lineBuffer = new byte[MaxEnvelopeBytes];
        private int _prefixLength;
        private int _lineBufferLength;
        private long _lineLength;
        private byte _lastByte;
        private int _count;
        private int _next;
        private int _total;
        private int _messageIndex;
        private int _lineStart;
        private int _currentContentStart = -1;
        private int _currentSeparatorStart = -1;
        private string _currentEnvelope = string.Empty;
        private bool _previousBlank = true;

        internal StreamTailScanner(int maxMessages)
        {
            _maxMessages = maxMessages;
            _ring = new (int Index, int Offset, int Length, string Envelope)[maxMessages];
        }

        internal int TotalMessages => _total;

        internal void Append(int chunkOffset, ReadOnlySpan<byte> data)
        {
            var position = 0;
            while (position < data.Length)
            {
                var relativeNewline = data[position..].IndexOf((byte)'\n');
                var segmentEnd = relativeNewline < 0 ? data.Length : position + relativeNewline;
                var segmentLength = segmentEnd - position;
                if (segmentLength > 0)
                {
                    AppendSegment(data.Slice(position, segmentLength));
                }

                if (relativeNewline < 0)
                {
                    return;
                }

                var afterLine = chunkOffset + segmentEnd + 1;
                CompleteLine(_lineStart, afterLine);
                _lineStart = afterLine;
                position = segmentEnd + 1;
            }
        }

        internal void Finish(int sourceSize)
        {
            if (_lineStart < sourceSize)
            {
                CompleteLine(_lineStart, sourceSize);
            }

            if (_currentContentStart >= 0 && _currentContentStart <= sourceSize)
            {
                Add(_messageIndex, _currentContentStart, sourceSize - _currentContentStart, _currentEnvelope);
            }
            else if (_currentSeparatorStart < 0 && sourceSize > 0)
            {
                Add(0, 0, sourceSize, string.Empty);
            }
        }

        internal List<RawMessage> Messages()
        {
            var result = new List<RawMessage>(_count);
            var oldest = _count < _maxMessages ? 0 : _next;
            for (var position = 0; position < _count; position++)
            {
                var slot = _ring[(oldest + position) % _maxMessages];
                result.Add(new RawMessage(slot.Index, slot.Offset, slot.Length, slot.Envelope));
            }

            return result;
        }

        private void AppendSegment(ReadOnlySpan<byte> segment)
        {
            if (_prefixLength < _prefix.Length)
            {
                var copy = Math.Min(_prefix.Length - _prefixLength, segment.Length);
                segment[..copy].CopyTo(_prefix.AsSpan(_prefixLength));
                _prefixLength += copy;
            }

            if (_lineBufferLength < _lineBuffer.Length)
            {
                var copy = Math.Min(_lineBuffer.Length - _lineBufferLength, segment.Length);
                segment[..copy].CopyTo(_lineBuffer.AsSpan(_lineBufferLength));
                _lineBufferLength += copy;
            }

            _lineLength += segment.Length;
            _lastByte = segment[^1];
        }

        private void CompleteLine(int lineStart, int afterLine)
        {
            var checkLength = _lineLength > 0 && _lastByte == (byte)'\r' ? _lineLength - 1 : _lineLength;
            var isSeparator = _previousBlank &&
                checkLength >= 5 &&
                _prefixLength >= 5 &&
                _prefix.AsSpan().SequenceEqual("From "u8);
            if (isSeparator)
            {
                if (_currentContentStart >= 0)
                {
                    Add(_messageIndex++, _currentContentStart, lineStart - _currentContentStart, _currentEnvelope);
                }

                _currentSeparatorStart = lineStart;
                _currentContentStart = afterLine;
                var envelopeLength = (int)Math.Min(checkLength, _lineBufferLength);
                _currentEnvelope = Encoding.Latin1.GetString(_lineBuffer, 0, envelopeLength);
            }

            _previousBlank = checkLength == 0;
            _lineLength = 0;
            _prefixLength = 0;
            _lineBufferLength = 0;
            _lastByte = 0;
        }

        private void Add(int messageIndex, int offset, int length, string envelope)
        {
            _ring[_next] = (messageIndex, offset, length, envelope);
            _next = (_next + 1) % _maxMessages;
            if (_count < _maxMessages)
            {
                _count++;
            }

            _total++;
        }
    }
}
