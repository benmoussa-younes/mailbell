// SPDX-FileCopyrightText: 2026 Younes BENMOUSSA <younes.benmoussa@bit-crafts.com>
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Text;
using Mailbell.Core.Mbox;

namespace Mailbell.Core.Tests;

public sealed class TextDecoderTests
{
    [Fact]
    public void Utf8_bytes_decode()
    {
        var bytes = Encoding.UTF8.GetBytes("Rapport de sécurité");

        Assert.Equal("Rapport de sécurité", TextDecoder.Decode(bytes, "utf-8"));
        Assert.Equal("Rapport de sécurité", TextDecoder.Decode(bytes, null));
    }

    [Fact]
    public void Latin1_charsets_decode_single_bytes()
    {
        Assert.Equal("é", TextDecoder.Decode([0xE9], "iso-8859-1"));
        Assert.Equal("é", TextDecoder.Decode([0xE9], "latin1"));
        Assert.Equal("é", TextDecoder.Decode([0xE9], "LATIN-1"));
    }

    [Fact]
    public void Unknown_charsets_decode_as_utf8()
    {
        var bytes = Encoding.UTF8.GetBytes("sécurité");

        Assert.Equal("sécurité", TextDecoder.Decode(bytes, "us-ascii"));
        Assert.Equal("sécurité", TextDecoder.Decode(bytes, "windows-1252"));
    }

    [Fact]
    public void Invalid_utf8_sequences_are_replaced()
    {
        Assert.Equal("\uFFFD\uFFFD", TextDecoder.Decode([0xFF, 0xFE], "utf-8"));
    }

    [Fact]
    public void Quoted_printable_encoded_words_are_decoded()
    {
        Assert.Equal("Security audit", TextDecoder.DecodeEncodedWords("=?UTF-8?Q?Security_audit?="));
        Assert.Equal("Audit <audit@example.test>", TextDecoder.DecodeEncodedWords("=?UTF-8?Q?Audit?= <audit@example.test>"));
    }

    [Fact]
    public void Base64_encoded_words_are_decoded()
    {
        Assert.Equal(
            "Rapport de securite",
            TextDecoder.DecodeEncodedWords("=?UTF-8?B?UmFwcG9ydCBkZSBzZWN1cml0ZQ==?="));
        Assert.Equal("é", TextDecoder.DecodeEncodedWords("=?ISO-8859-1?B?6Q==?="));
    }

    [Fact]
    public void Adjacent_encoded_words_are_joined()
    {
        Assert.Equal(
            "onetwo",
            TextDecoder.DecodeEncodedWords("=?UTF-8?Q?one?= =?UTF-8?Q?two?="));
    }

    [Fact]
    public void Malformed_encoded_words_stay_literal()
    {
        Assert.Equal("=?UTF-8?Q?broken", TextDecoder.DecodeEncodedWords("=?UTF-8?Q?broken"));
        Assert.Equal("=?x?=", TextDecoder.DecodeEncodedWords("=?x?="));
        Assert.Equal("plain text", TextDecoder.DecodeEncodedWords("plain text"));
        Assert.Equal("=?UTF-8?Z?abc?=", TextDecoder.DecodeEncodedWords("=?UTF-8?Z?abc?="));
    }
}
