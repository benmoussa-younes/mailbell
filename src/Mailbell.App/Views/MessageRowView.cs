// SPDX-FileCopyrightText: 2026 Younes BENMOUSSA <younes.benmoussa@bit-crafts.com>
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Layout;
using Avalonia.Media;
using Core.UI.Adwaita;
using Mailbell.Core.Presentation;

namespace Mailbell.App.Views;

internal sealed class MessageRowView : UserControl
{
    private readonly Ellipse _dot;
    private readonly TextBlock _sender;
    private readonly TextBlock _date;
    private readonly TextBlock _subject;
    private readonly TextBlock _preview;

    internal MessageRowView(MailMessageItem item)
    {
        ArgumentNullException.ThrowIfNull(item);

        Item = item;
        _dot = new Ellipse
        {
            Width = 8,
            Height = 8,
            Margin = new Thickness(0, 6, 10, 0),
            VerticalAlignment = VerticalAlignment.Top,
            IsVisible = !item.IsRead,
            Fill = ThemeResources.ResolveBrush("PrimaryBrush"),
        };
        _sender = new TextBlock
        {
            Text = item.From,
            FontSize = 12,
            FontWeight = item.IsRead || item.IsDeleted ? FontWeight.Normal : FontWeight.SemiBold,
            TextTrimming = TextTrimming.CharacterEllipsis,
        };
        _date = new TextBlock
        {
            Text = item.DateText,
            Classes = { "muted" },
            FontSize = 11,
            Margin = new Thickness(10, 0, 0, 0),
        };
        _subject = new TextBlock
        {
            Text = item.Subject,
            FontSize = 14,
            FontWeight = item.IsRead ? FontWeight.Normal : FontWeight.SemiBold,
            TextTrimming = TextTrimming.CharacterEllipsis,
        };
        _preview = new TextBlock
        {
            Text = item.Preview,
            Classes = { "muted" },
            FontSize = 12,
            TextTrimming = TextTrimming.CharacterEllipsis,
        };

        var top = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        Grid.SetColumn(_date, 1);
        top.Children.Add(_sender);
        top.Children.Add(_date);

        var stack = new StackPanel
        {
            Spacing = 4,
            Children = { top, _subject, _preview },
        };
        var grid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("Auto,*"),
            Margin = new Thickness(6, 8, 8, 8),
        };
        Grid.SetColumn(stack, 1);
        grid.Children.Add(_dot);
        grid.Children.Add(stack);
        if (item.IsDeleted)
        {
            grid.Opacity = 0.55;
        }

        Content = grid;

        var state = item.IsDeleted ? "hidden" : item.IsRead ? "read" : "unread";
        AutomationProperties.SetName(
            this,
            string.Create(
                CultureInfo.InvariantCulture,
                $"{item.Subject}, from {item.From}, {item.DateText}, {state}"));
    }

    internal MailMessageItem Item { get; }

    internal string MessageId => Item.Id;

    internal string Sender => _sender.Text ?? string.Empty;

    internal string SubjectText => _subject.Text ?? string.Empty;

    internal string PreviewText => _preview.Text ?? string.Empty;

    internal string DateText => _date.Text ?? string.Empty;

    internal bool IsUnread => _dot.IsVisible;

    internal bool IsDeleted => Item.IsDeleted;
}
