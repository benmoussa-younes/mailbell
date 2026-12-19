// SPDX-FileCopyrightText: 2026 Younes BENMOUSSA <younes.benmoussa@bit-crafts.com>
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Text;
using Mailbell.Core.Mbox;
using Mailbell.Core.Model;
using Mailbell.Core.Services;
using Mailbell.Core.Tests.Fakes;

namespace Mailbell.Core.Tests;

public sealed class ParserBudgetTests
{
    [Fact]
    public void A_message_at_the_part_limit_parses_and_one_above_is_refused()
    {
        var atLimit = MultipartParts(MboxMessageParser.MaxMultipartParts);
        var parsed = MboxMessageParser.TryParse(
            "/var/mail/test",
            new RawMessage(0, 0, atLimit.Length, string.Empty),
            atLimit);
        Assert.True(parsed.IsSuccess);

        var above = MultipartParts(MboxMessageParser.MaxMultipartParts + 1);
        var refused = MboxMessageParser.TryParse(
            "/var/mail/test",
            new RawMessage(0, 0, above.Length, string.Empty),
            above);
        Assert.False(refused.IsSuccess);
        Assert.Equal(MailboxErrorCodes.MessageMalformed, refused.Error.Code);
    }

    [Fact]
    public void Too_many_headers_and_a_long_header_line_are_refused()
    {
        var headers = new StringBuilder("From a@b\n");
        for (var index = 0; index <= MboxMessageParser.MaxHeaders; index++)
        {
            headers.Append("X-H").Append(index).Append(": value\n");
        }

        var withHeaders = Encoding.UTF8.GetBytes(headers.Append('\n').Append("body\n").ToString());
        var refusedHeaders = MboxMessageParser.TryParse(
            "/var/mail/test",
            new RawMessage(0, 0, withHeaders.Length, string.Empty),
            withHeaders);
        Assert.False(refusedHeaders.IsSuccess);
        Assert.Equal(MailboxErrorCodes.MessageMalformed, refusedHeaders.Error.Code);

        var longLine = Encoding.UTF8.GetBytes(
            string.Concat("Subject: ", new string('x', MboxMessageParser.MaxHeaderLineBytes), "\n\nbody\n"));
        var refusedLine = MboxMessageParser.TryParse(
            "/var/mail/test",
            new RawMessage(0, 0, longLine.Length, string.Empty),
            longLine);
        Assert.False(refusedLine.IsSuccess);
        Assert.Equal(MailboxErrorCodes.MessageMalformed, refusedLine.Error.Code);
    }

    [Fact]
    public void Too_many_attachments_are_refused()
    {
        var builder = new StringBuilder("From: a@b\nSubject: t\nContent-Type: multipart/mixed; boundary=b\n\n");
        for (var index = 0; index <= MboxMessageParser.MaxAttachments; index++)
        {
            builder.Append("--b\nContent-Type: application/pdf; name=\"f")
                .Append(index)
                .Append("\"\n\nx\n");
        }

        builder.Append("--b--\n");
        var bytes = Encoding.UTF8.GetBytes(builder.ToString());
        var result = MboxMessageParser.TryParse(
            "/var/mail/test",
            new RawMessage(0, 0, bytes.Length, string.Empty),
            bytes);
        Assert.False(result.IsSuccess);
        Assert.Equal(MailboxErrorCodes.MessageMalformed, result.Error.Code);
    }

    [Fact]
    public void A_source_above_the_message_budget_stops_with_an_error()
    {
        var files = new FakeMailboxFileSystem();
        var builder = new StringBuilder();
        for (var index = 0; index < MailboxService.MaxMessagesPerSource + 1; index++)
        {
            builder.Append("From a@b Mon Jan  1 00:00:00 2026\nSubject: s")
                .Append(index)
                .Append("\n\nbody\n\n");
        }

        files.SetFile("/var/mail/test", builder.ToString());
        var service = new MailboxService(files, new MemoryStateStore());

        var result = service.Scan([new MailboxSource("System mail", "/var/mail/test")]);

        Assert.True(result.TryGetValue(out var scan));
        Assert.Equal(MailboxService.MaxMessages, scan.Messages.Count);
        Assert.Equal(MailboxService.MaxMessagesPerSource, scan.Sources[0].MessageCount);
        Assert.Contains(scan.Errors, error => error.Message.Contains("too many messages", StringComparison.Ordinal));
        Assert.Contains(scan.Messages, static message => message.Subject == "s10000");
        Assert.DoesNotContain(scan.Messages, static message => message.Subject == "s0");
    }


    [Fact]
    public void Mbox_fallback_and_search_only_parse_the_tail_window()
    {
        var files = new FakeMailboxFileSystem();
        const string old =
            "From a@b Mon Jan  1 00:00:00 2026\nMessage-Id: <dup@x>\nSubject: old\n\nold needle\n\n";
        var oldBytes = System.Text.Encoding.UTF8.GetBytes(old);
        var raw = new RawMessage(0, 0, oldBytes.Length, "From a@b Mon Jan  1 00:00:00 2026");
        var oldId = MboxMessageParser.Parse("/var/mail/test", raw, oldBytes).MessageId;
        var builder = new StringBuilder(old);
        for (var index = 0; index < MailboxService.MaxMessagesPerSource; index++)
        {
            builder.Append("From a@b Mon Jan  1 00:00:00 2026\nMessage-Id: <dup@x>\nSubject: fill")
                .Append(index)
                .Append("\n\nbody\n\n");
        }

        files.SetFile("/var/mail/test", builder.ToString());
        var service = new MailboxService(files, new MemoryStateStore());

        Assert.False(service.MatchesBody("/var/mail/test", oldId, "needle"));

        var scan = service.Scan([new MailboxSource("System mail", "/var/mail/test")]);
        Assert.True(scan.TryGetValue(out var snapshot));
        Assert.Contains(snapshot.Messages, static message => message.Subject == "fill9999");
        Assert.DoesNotContain(snapshot.Messages, static message => message.Subject == "old");
        var tail = snapshot.Messages.First(static message => message.Subject == "fill9999");
        Assert.True(service.MatchesBody("/var/mail/test", tail.Id, "body"));
    }

    [Fact]
    public void Nested_multipart_parts_share_the_global_budget()
    {
        var builder = new StringBuilder("From: a@b\nSubject: nested\nContent-Type: multipart/mixed; boundary=o\n\n");
        for (var index = 0; index < 100; index++)
        {
            builder.Append("--o\nContent-Type: multipart/mixed; boundary=b\n\n--b\n\n--b--\n");
        }

        builder.Append("--o--\n");
        var bytes = Encoding.UTF8.GetBytes(builder.ToString());
        var result = MboxMessageParser.TryParse(
            "/var/mail/test",
            new RawMessage(0, 0, bytes.Length, string.Empty),
            bytes);

        Assert.False(result.IsSuccess);
        Assert.Equal(MailboxErrorCodes.MessageMalformed, result.Error.Code);
    }

    [Fact]
    public void Parsed_message_ids_match_the_canonical_identity_formula()
    {
        var message = string.Concat(
            "From sender@example.test Mon Jan  1 10:00:00 2026\n",
            "From: Sender <sender@example.test>\n",
            "Message-Id: <abc@example.test>\n",
            "Subject: identity\n",
            "Date: Thu, 01 Jan 2026 10:00:00 +0000\n",
            "\n",
            "body line\n");
        var bytes = Encoding.UTF8.GetBytes(message);
        var raw = new RawMessage(0, 0, bytes.Length, "From sender@example.test Mon Jan  1 10:00:00 2026");

        var parsed = MboxMessageParser.Parse("/var/mail/test", raw, bytes);

        var canonical = MessageIdentity.Canonical(
            parsed.MessageIdHeader,
            parsed.From,
            parsed.To,
            parsed.Subject,
            parsed.DateText,
            parsed.Body);
        Assert.Equal(MessageIdentity.Compute("/var/mail/test", canonical), parsed.MessageId);
        Assert.Equal("e572d95ff6c3e3ce2648e65dd54723e0", MessageIdentity.Compute("/var/mail/test", "mid:<a@b>"));
        Assert.Equal("5a264c8fbb9fe56162beb2cbee2db61f", MessageIdentity.Compute("/var/mail/test", "hdr:a\nb\nc\nd\ne"));
    }

    [Fact]
    public void Malformed_input_never_throws()
    {
        var random = new Random(42);
        const string alphabet = "From: abc<>/&;#?=\n\r\t -_0123456789xXABCDEF";
        var sample = new StringBuilder();
        for (var index = 0; index < 60_000; index++)
        {
            byte[] bytes;
            if (index % 3 == 0)
            {
                bytes = new byte[random.Next(0, 300)];
                random.NextBytes(bytes);
            }
            else
            {
                sample.Clear();
                var length = random.Next(0, 300);
                for (var character = 0; character < length; character++)
                {
                    sample.Append(alphabet[random.Next(alphabet.Length)]);
                }

                bytes = Encoding.Latin1.GetBytes(sample.ToString());
            }

            foreach (var raw in MboxReader.Enumerate(bytes))
            {
                var result = MboxMessageParser.TryParse("/var/mail/test", raw, bytes.AsSpan(raw.Offset, raw.Length));
                if (result.TryGetValue(out var parsed))
                {
                    HtmlTextConverter.Convert(parsed.Body);
                    TextDecoder.DecodeEncodedWords(parsed.Subject);
                }
            }
        }
    }

    private static byte[] MultipartParts(int count)
    {
        var builder = new StringBuilder("From: a@b\nSubject: parts\nContent-Type: multipart/mixed; boundary=b\n\n");
        for (var index = 0; index < count; index++)
        {
            builder.Append("--b\n\n");
        }

        builder.Append("--b--\n");
        return Encoding.UTF8.GetBytes(builder.ToString());
    }
}
