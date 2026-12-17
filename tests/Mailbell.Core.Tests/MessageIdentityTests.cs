// SPDX-FileCopyrightText: 2026 Younes BENMOUSSA <younes.benmoussa@bit-crafts.com>
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Text.RegularExpressions;
using Mailbell.Core.Mbox;

namespace Mailbell.Core.Tests;

public sealed class MessageIdentityTests
{
    [Fact]
    public void A_message_id_header_wins_over_the_other_headers()
    {
        Assert.Equal(
            "mid:<abc@example.test>",
            MessageIdentity.Canonical("  <abc@example.test>  ", "a", "b", "c", "d", "e"));
    }

    [Fact]
    public void Missing_or_blank_message_id_falls_back_to_headers_and_body()
    {
        const string expected = "hdr:a\nb\nc\nd\ne";
        Assert.Equal(expected, MessageIdentity.Canonical(null, "a", "b", "c", "d", "e"));
        Assert.Equal(expected, MessageIdentity.Canonical("   ", "a", "b", "c", "d", "e"));
    }

    [Fact]
    public void The_hash_is_stable_and_depends_on_the_source_path()
    {
        var first = MessageIdentity.Compute("/var/mail/test", "mid:<a@b>");

        Assert.Equal(first, MessageIdentity.Compute("/var/mail/test", "mid:<a@b>"));
        Assert.NotEqual(first, MessageIdentity.Compute("/var/mail/other", "mid:<a@b>"));
        Assert.NotEqual(first, MessageIdentity.Compute("/var/mail/test", "mid:<c@d>"));
        Assert.Equal(32, first.Length);
        Assert.Matches(new Regex("^[0-9a-f]{32}$"), first);
    }

    [Fact]
    public void Duplicate_occurrences_get_distinct_hashes()
    {
        var first = MessageIdentity.Compute("/var/mail/test", "mid:<a@b>", 0);
        var second = MessageIdentity.Compute("/var/mail/test", "mid:<a@b>", 1);
        var third = MessageIdentity.Compute("/var/mail/test", "mid:<a@b>", 2);

        Assert.NotEqual(first, second);
        Assert.NotEqual(second, third);
        Assert.Equal(first, MessageIdentity.Compute("/var/mail/test", "mid:<a@b>"));
        Assert.Equal(second, MessageIdentity.Compute("/var/mail/test", "mid:<a@b>", 1));
    }

    [Fact]
    public void Invalid_arguments_are_refused()
    {
        Assert.Throws<ArgumentException>(() => MessageIdentity.Compute(" ", "content"));
        Assert.Throws<ArgumentNullException>(() => MessageIdentity.Compute("/var/mail/test", null!));
        Assert.Throws<ArgumentOutOfRangeException>(() => MessageIdentity.Compute("/var/mail/test", "content", -1));
    }
}
