// SPDX-FileCopyrightText: 2026 Younes BENMOUSSA <younes.benmoussa@bit-crafts.com>
// SPDX-License-Identifier: GPL-3.0-or-later

using Mailbell.Core.Model;

namespace Mailbell.Core.Tests;

public sealed class MailPreviewTests
{
    [Fact]
    public void Whitespace_is_collapsed_and_trimmed()
    {
        Assert.Equal("hello world", MailPreview.Summarize("  hello\n\tworld  "));
    }

    [Fact]
    public void Long_text_is_truncated_without_a_trailing_space()
    {
        Assert.Equal("abcdefghij", MailPreview.Summarize("abcdefghij", 10));
        Assert.Equal("abc def", MailPreview.Summarize("abc def ghi", 7));
        Assert.True(MailPreview.Summarize(new string('a', 500)).Length <= MailPreview.DefaultLength);
    }

    [Fact]
    public void Empty_and_whitespace_bodies_are_empty()
    {
        Assert.Equal(string.Empty, MailPreview.Summarize(string.Empty));
        Assert.Equal(string.Empty, MailPreview.Summarize(" \n\t "));
    }

    [Fact]
    public void Unicode_text_is_preserved()
    {
        Assert.Equal("Résumé ✅", MailPreview.Summarize("Résumé ✅"));
    }

    [Fact]
    public void Invalid_arguments_are_refused()
    {
        Assert.Throws<ArgumentNullException>(() => MailPreview.Summarize(null!));
        Assert.Throws<ArgumentOutOfRangeException>(() => MailPreview.Summarize("text", 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => MailPreview.Summarize("text", -5));
    }
}
