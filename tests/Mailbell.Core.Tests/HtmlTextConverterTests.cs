// SPDX-FileCopyrightText: 2026 Younes BENMOUSSA <younes.benmoussa@bit-crafts.com>
// SPDX-License-Identifier: GPL-3.0-or-later

using Mailbell.Core.Mbox;

namespace Mailbell.Core.Tests;

public sealed class HtmlTextConverterTests
{
    [Fact]
    public void Paragraphs_and_breaks_become_lines()
    {
        var text = HtmlTextConverter.Convert("<p>Hello</p><div>World<br/>again</div>");

        Assert.Equal("Hello\nWorld\nagain", text);
    }

    [Fact]
    public void Script_style_and_comments_are_removed()
    {
        var text = HtmlTextConverter.Convert("<style>p{color:red}</style><p>safe</p><!-- hidden --><script>alert('x')</script>");

        Assert.Equal("safe", text);
    }

    [Fact]
    public void Entities_are_decoded()
    {
        Assert.Equal("a & b < c > d \"e\" 'f' \u00e9", HtmlTextConverter.Convert("a &amp; b &lt; c &gt; d &quot;e&quot; &#39;f&#39; &#xE9;"));
    }

    [Fact]
    public void List_items_get_a_dash()
    {
        var text = HtmlTextConverter.Convert("<ul><li>one</li><li>two</li></ul>");

        Assert.Contains("- one", text, StringComparison.Ordinal);
        Assert.Contains("- two", text, StringComparison.Ordinal);
    }

    [Fact]
    public void Blank_lines_are_collapsed()
    {
        Assert.Equal("a\n\nb", HtmlTextConverter.Convert("<p>a</p><p></p><p></p><p>b</p>"));
    }

    [Fact]
    public void An_unclosed_tag_stops_output()
    {
        Assert.Equal("text", HtmlTextConverter.Convert("text <b"));
    }

    [Fact]
    public void Unknown_entities_are_kept_literal()
    {
        Assert.Equal("&unknown;", HtmlTextConverter.Convert("&unknown;"));
    }
}
