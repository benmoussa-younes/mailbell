// SPDX-FileCopyrightText: 2026 Younes BENMOUSSA <younes.benmoussa@bit-crafts.com>
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Text;
using Core.Results;
using Mailbell.Core.Mbox;
using Mailbell.Core.Model;

namespace Mailbell.Core.Tests;

public sealed class MboxReaderTests
{
    [Fact]
    public void A_file_without_a_from_line_is_one_message()
    {
        var data = Encoding.UTF8.GetBytes("Subject: one\n\nbody\n");

        var messages = MboxReader.Split(data);

        var message = Assert.Single(messages);
        Assert.Equal(0, message.Offset);
        Assert.Equal(data.Length, message.Length);
        Assert.Equal(string.Empty, message.EnvelopeLine);
    }

    [Fact]
    public void Empty_input_has_no_messages()
    {
        Assert.Empty(MboxReader.Split([]));
    }

    [Fact]
    public void Two_mbox_messages_split_on_the_envelope_line()
    {
        var data = Encoding.UTF8.GetBytes(string.Concat(
            "From a@example.test Mon Jan  1 00:00:00 2026\n",
            "Subject: first\n",
            "\n",
            "first body\n",
            "\n",
            "From b@example.test Tue Jan  2 00:00:00 2026\n",
            "Subject: second\n",
            "\n",
            "second body\n"));

        var messages = MboxReader.Split(data);

        Assert.Equal(2, messages.Count);
        Assert.Equal("From a@example.test Mon Jan  1 00:00:00 2026", messages[0].EnvelopeLine);
        Assert.Equal("From b@example.test Tue Jan  2 00:00:00 2026", messages[1].EnvelopeLine);
        Assert.Equal("Subject: second", Encoding.UTF8.GetString(data, messages[1].Offset, 15));
    }

    [Fact]
    public void An_unescaped_from_line_in_the_body_stays_in_the_message()
    {
        var data = Encoding.UTF8.GetBytes(string.Concat(
            "From a@example.test Mon Jan  1 00:00:00 2026\n",
            "Subject: one\n",
            "\n",
            "first body line\n",
            "From without a blank before it\n",
            "still body\n"));

        var messages = MboxReader.Split(data);

        var message = Assert.Single(messages);
        Assert.Contains("still body", Encoding.UTF8.GetString(data, message.Offset, message.Length), StringComparison.Ordinal);
    }

    [Fact]
    public void Escaped_from_lines_in_the_body_do_not_split()
    {
        var data = Encoding.UTF8.GetBytes(string.Concat(
            "From a@example.test Mon Jan  1 00:00:00 2026\n",
            "Subject: one\n",
            "\n",
            ">From escaped\n",
            "\n",
            ">From another\n"));

        Assert.Single(MboxReader.Split(data));
    }

    [Fact]
    public void Crlf_separators_are_accepted()
    {
        var data = Encoding.UTF8.GetBytes(string.Concat(
            "From a@example.test Mon Jan  1 00:00:00 2026\r\n",
            "Subject: one\r\n",
            "\r\n",
            "body\r\n",
            "\r\n",
            "From b@example.test Tue Jan  2 00:00:00 2026\r\n",
            "Subject: two\r\n",
            "\r\n",
            "body\r\n"));

        Assert.Equal(2, MboxReader.Split(data).Count);
    }

    [Fact]
    public void Stream_tail_matches_in_memory_tail_across_chunk_boundaries()
    {
        var samples = new[]
        {
            string.Empty,
            "Subject: one\n\nbody\n",
            string.Concat(
                "From a@example.test Mon Jan  1 00:00:00 2026\n",
                "Subject: one\n\nbody one\n\n",
                "From b@example.test Tue Jan  2 00:00:00 2026\n",
                "Subject: two\n\nbody two\n"),
            string.Concat(
                "From a@example.test Mon Jan  1 00:00:00 2026\r\n",
                "Subject: one\r\n\r\nbody\r\n\r\n",
                "From b@example.test Tue Jan  2 00:00:00 2026\r\n",
                "Subject: two\r\n\r\nbody\r\n",
                "From c@example.test Wed Jan  3 00:00:00 2026\r\n",
                "Subject: three\r\n\r\nbody\r\n"),
        };

        foreach (var sample in samples)
        {
            var data = Encoding.UTF8.GetBytes(sample);
            foreach (var maxMessages in new[] { 1, 2, 5 })
            {
                var expected = MboxReader.Tail(data, maxMessages, out var expectedTotal);
                foreach (var chunk in new[] { 1, 2, 3, 5, 7, 16, 64, 1024 })
                {
                    var result = MboxReader.TailStream(
                        data.Length,
                        data.Length,
                        maxMessages,
                        chunk,
                        (offset, length) => Result<byte[]>.Success(data.AsSpan((int)offset, length).ToArray()),
                        out var total);

                    Assert.True(result.IsSuccess);
                    Assert.Equal(expectedTotal, total);
                    Assert.Equal(expected.Count, result.Value.Count);
                    for (var index = 0; index < expected.Count; index++)
                    {
                        Assert.Equal(expected[index].Index, result.Value[index].Index);
                        Assert.Equal(expected[index].Offset, result.Value[index].Offset);
                        Assert.Equal(expected[index].Length, result.Value[index].Length);
                        Assert.Equal(expected[index].EnvelopeLine, result.Value[index].EnvelopeLine);
                    }
                }
            }
        }
    }

    [Fact]
    public void Stream_tail_refuses_a_source_above_the_bound_and_propagates_slice_errors()
    {
        var oversized = MboxReader.TailStream(
            100,
            50,
            10,
            8,
            (_, _) => Result<byte[]>.Success(new byte[8]),
            out _);
        Assert.False(oversized.IsSuccess);
        Assert.Equal(MailboxErrorCodes.SourceTooLarge, oversized.Error.Code);

        var failed = MboxReader.TailStream(
            10,
            100,
            10,
            4,
            (_, _) => Result<byte[]>.Failure(new CoreError(MailboxErrorCodes.SourceUnreadable, "changed")),
            out _);
        Assert.False(failed.IsSuccess);
        Assert.Equal(MailboxErrorCodes.SourceUnreadable, failed.Error.Code);
    }
}
