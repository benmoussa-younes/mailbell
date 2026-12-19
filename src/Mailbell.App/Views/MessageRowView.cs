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
    internal const double RowHeight = 78;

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
            IsHitTestVisible = false,
        };
        ThemeResources.Bind(_dot, Shape.FillProperty, "PrimaryBrush");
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
            HorizontalAlignment = HorizontalAlignment.Right,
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

        var grid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"),
            RowDefinitions = new RowDefinitions("Auto,Auto,Auto"),
            Margin = new Thickness(6, 8, 8, 8),
            Height = RowHeight,
            ClipToBounds = true,
        };
        Grid.SetRowSpan(_dot, 3);
        Grid.SetColumn(_sender, 1);
        Grid.SetRow(_sender, 0);
        Grid.SetColumn(_date, 2);
        Grid.SetRow(_date, 0);
        Grid.SetColumn(_subject, 1);
        Grid.SetColumnSpan(_subject, 2);
        Grid.SetRow(_subject, 1);
        Grid.SetColumn(_preview, 1);
        Grid.SetColumnSpan(_preview, 2);
        Grid.SetRow(_preview, 2);
        grid.Children.Add(_dot);
        grid.Children.Add(_sender);
        grid.Children.Add(_date);
        grid.Children.Add(_subject);
        grid.Children.Add(_preview);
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

    internal Ellipse UnreadDot => _dot;

    internal bool IsDeleted => Item.IsDeleted;
}
