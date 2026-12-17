// SPDX-FileCopyrightText: 2026 Younes BENMOUSSA <younes.benmoussa@bit-crafts.com>
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Text;
using Mailbell.Core.Mbox;

namespace Mailbell.Core.Tests;

public sealed class MboxMessageParserTests
{
    [Fact]
    public void Folded_headers_and_encoded_words_are_decoded()
    {
        var message = Parse(Message(
            "From: =?UTF-8?Q?Audit?= <audit@example.test>\n",
            "Subject: =?UTF-8?B?UmFwcG9ydCBkZSBzZWN1cml0ZQ==?=\n",
            "Date: Mon, 01 Jan 2026 10:00:00 +0000\n",
            "X-Long: first\n second\n",
            "\n",
            "body\n"));

        Assert.Equal("Audit <audit@example.test>", message.From);
        Assert.Equal("Rapport de securite", message.Subject);
        Assert.Equal(2026, message.Date?.Year);
        Assert.Equal("body", message.Body);
    }

    [Fact]
    public void Missing_headers_get_defaults_and_the_envelope_sender()
    {
        var message = Parse(string.Concat(
            "From root@example.test Mon Jan  1 00:00:00 2026\n",
            "\n",
            "plain body\n"));

        Assert.Equal("root@example.test", message.From);
        Assert.Equal("Undisclosed recipients", message.To);
        Assert.Equal("(no subject)", message.Subject);
        Assert.Equal("plain body", message.Body);
        Assert.Null(message.Date);
    }

    [Fact]
    public void Quoted_printable_soft_breaks_and_hex_bytes_decode()
    {
        var message = Parse(Message(
            "From: audit@example.test\n",
            "Subject: qp\n",
            "Content-Type: text/plain; charset=utf-8\n",
            "Content-Transfer-Encoding: quoted-printable\n",
            "\n",
            "Caf=C3=A9 =\n",
            "suite\n"));

        Assert.Equal("Café suite", message.Body);
    }

    [Fact]
    public void Base64_bodies_decode()
    {
        var payload = Convert.ToBase64String(Encoding.UTF8.GetBytes("décodé"));
        var message = Parse(Message(
            "From: audit@example.test\n",
            "Subject: b64\n",
            "Content-Type: text/plain; charset=utf-8\n",
            "Content-Transfer-Encoding: base64\n",
            "\n",
            payload,
            "\n"));

        Assert.Equal("décodé", message.Body);
    }

    [Fact]
    public void Invalid_base64_falls_back_to_raw_text()
    {
        var message = Parse(Message(
            "From: audit@example.test\n",
            "Subject: b64\n",
            "Content-Transfer-Encoding: base64\n",
            "\n",
            "not base64 !!!\n"));

        Assert.Contains("not base64", message.Body, StringComparison.Ordinal);
    }

    [Fact]
    public void Mboxrd_escaped_from_lines_are_unescaped()
    {
        var message = Parse(Message(
            "From: audit@example.test\n",
            "Subject: md\n",
            "\n",
            ">From one\n",
            ">>From two\n"));

        Assert.Equal("From one\n>From two", message.Body);
    }

    [Fact]
    public void Multipart_alternative_prefers_text_plain()
    {
        var message = Parse(Message(
            "From: audit@example.test\n",
            "Subject: alt\n",
            "Content-Type: multipart/alternative; boundary=alt\n",
            "\n",
            "--alt\n",
            "Content-Type: text/plain; charset=utf-8\n",
            "\n",
            "plain wins\n",
            "--alt\n",
            "Content-Type: text/html; charset=utf-8\n",
            "\n",
            "<p>html loses</p>\n",
            "--alt--\n"));

        Assert.Equal("plain wins", message.Body);
        Assert.False(message.IsHtmlConverted);
    }

    [Fact]
    public void Nested_multipart_reads_text_and_lists_attachments()
    {
        var message = Parse(Message(
            "From: cron@example.test\n",
            "Subject: nested\n",
            "MIME-Version: 1.0\n",
            "Content-Type: multipart/mixed; boundary=outer\n",
            "\n",
            "--outer\n",
            "Content-Type: multipart/alternative; boundary=inner\n",
            "\n",
            "--inner\n",
            "Content-Type: text/plain; charset=utf-8\n",
            "\n",
            "report body\n",
            "--inner\n",
            "Content-Type: text/html; charset=utf-8\n",
            "\n",
            "<p>report html</p>\n",
            "--inner--\n",
            "--outer\n",
            "Content-Type: application/pdf; name=\"report.pdf\"\n",
            "Content-Disposition: attachment; filename=\"report.pdf\"\n",
            "\n",
            "%%PDF\n",
            "--outer--\n"));

        Assert.Equal("report body", message.Body);
        Assert.Single(message.Attachments);
        Assert.Equal("report.pdf", message.Attachments[0]);
    }

    [Fact]
    public void Html_only_message_is_converted_to_safe_text()
    {
        var message = Parse(Message(
            "From: audit@example.test\n",
            "Subject: html\n",
            "Content-Type: text/html; charset=utf-8\n",
            "\n",
            "<html><body><p>Hello &amp; welcome</p><script>evil()</script></body></html>\n"));

        Assert.True(message.IsHtmlConverted);
        Assert.Equal("Hello & welcome", message.Body);
    }

    [Fact]
    public void Latin1_charset_is_decoded()
    {
        var bytes = new List<byte>();
        bytes.AddRange(Encoding.Latin1.GetBytes("From: audit@example.test\nSubject: latin\nContent-Type: text/plain; charset=iso-8859-1\n\ncaf"));
        bytes.Add(0xE9);
        bytes.Add((byte)'\n');

        var message = Parse(bytes.ToArray());

        Assert.Equal("café", message.Body);
    }

    [Fact]
    public void A_message_without_text_content_says_so()
    {
        var message = Parse(Message(
            "From: audit@example.test\n",
            "Subject: binary\n",
            "Content-Type: application/octet-stream\n",
            "Content-Disposition: attachment; filename=\"data.bin\"\n",
            "\n",
            "bytes\n"));

        Assert.Equal("(no text content)", message.Body);
        Assert.Single(message.Attachments);
    }

    [Fact]
    public void Message_id_ignores_status_headers_and_trailing_blank_lines()
    {
        var first = Parse(Message(
            "From: audit@example.test\n",
            "Subject: stable\n",
            "\n",
            "same body\n\n"));
        var second = Parse(Message(
            "From: audit@example.test\n",
            "Subject: stable\n",
            "Status: RO\n",
            "X-Status: A\n",
            "\n",
            "same body\n"));

        Assert.Equal(first.MessageId, second.MessageId);
    }

    [Fact]
    public void Message_id_is_stable_with_a_message_id_header()
    {
        var first = Parse(Message(
            "From: audit@example.test\n",
            "Subject: one\n",
            "Message-ID: <fixed@example.test>\n",
            "\n",
            "first\n"));
        var second = Parse(Message(
            "From: audit@example.test\n",
            "Subject: two\n",
            "Message-ID: <fixed@example.test>\n",
            "\n",
            "second\n"));

        Assert.Equal(first.MessageId, second.MessageId);
    }

    [Fact]
    public void Message_id_changes_with_the_body_or_the_source()
    {
        var content = Message("From: a@example.test\n", "Subject: one\n", "\n", "body\n");
        var raw = MboxReader.Split(Encoding.UTF8.GetBytes(content))[0];
        var bytes = Encoding.UTF8.GetBytes(content);
        var first = MboxMessageParser.Parse("/a", raw, bytes.AsSpan(raw.Offset, raw.Length));
        var second = MboxMessageParser.Parse("/b", raw, bytes.AsSpan(raw.Offset, raw.Length));
        var changed = Encoding.UTF8.GetBytes(content.Replace("body", "changed", StringComparison.Ordinal));
        var third = MboxMessageParser.Parse("/a", raw, changed.AsSpan(raw.Offset, raw.Length));

        Assert.NotEqual(first.MessageId, second.MessageId);
        Assert.NotEqual(first.MessageId, third.MessageId);
    }

    [Fact]
    public void Body_only_message_without_blank_line_has_no_body()
    {
        var message = Parse("From a@example.test Mon Jan  1 00:00:00 2026\nSubject: headers only\n");

        Assert.Equal("(no text content)", message.Body);
    }

    private static ParsedMessage Parse(string content)
    {
        var bytes = Encoding.UTF8.GetBytes(content);
        var messages = MboxReader.Split(bytes);
        Assert.NotEmpty(messages);
        var raw = messages[0];
        return MboxMessageParser.Parse("/tmp/sample", raw, bytes.AsSpan(raw.Offset, raw.Length));
    }

    private static ParsedMessage Parse(byte[] content)
    {
        var messages = MboxReader.Split(content);
        Assert.NotEmpty(messages);
        var raw = messages[0];
        return MboxMessageParser.Parse("/tmp/sample", raw, content.AsSpan(raw.Offset, raw.Length));
    }

    private static string Message(params string[] lines) =>
        string.Concat(
            "From envelope@example.test Mon Jan  1 00:00:00 2026\n",
            string.Concat(lines));
}
