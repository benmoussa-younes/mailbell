// SPDX-FileCopyrightText: 2026 Younes BENMOUSSA <younes.benmoussa@bit-crafts.com>
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Globalization;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Core.UI.Adwaita;
using Mailbell.Core.Presentation;

namespace Mailbell.App.Views;

internal sealed class SourceRowView : UserControl
{
    private readonly TextBlock _name;
    private readonly TextBlock _detail;
    private readonly Border _badge;
    private readonly TextBlock _badgeText;
    private readonly TextBlock _warning;

    internal SourceRowView(MailSourceItem item)
    {
        ArgumentNullException.ThrowIfNull(item);

        Item = item;
        _name = new TextBlock
        {
            Text = item.Name,
            TextTrimming = TextTrimming.CharacterEllipsis,
            Classes = { item.IsAll ? "heading" : "muted" },
        };
        _detail = new TextBlock
        {
            Text = item.Detail,
            Classes = { "muted" },
            FontSize = 12,
            TextTrimming = TextTrimming.CharacterEllipsis,
        };
        _badgeText = new TextBlock
        {
            Text = item.UnreadCount.ToString(CultureInfo.InvariantCulture),
            FontSize = 11,
            FontWeight = Avalonia.Media.FontWeight.SemiBold,
        };
        ThemeResources.Bind(_badgeText, TextBlock.ForegroundProperty, "PrimaryForegroundBrush");
        _badge = new Border
        {
            CornerRadius = new Avalonia.CornerRadius(9),
            Padding = new Avalonia.Thickness(6, 1),
            VerticalAlignment = VerticalAlignment.Center,
            IsVisible = item.UnreadCount > 0,
            Child = _badgeText,
        };
        ThemeResources.Bind(_badge, Border.BackgroundProperty, "PrimaryBrush");
        _warning = new TextBlock
        {
            Text = "!",
            FontWeight = Avalonia.Media.FontWeight.Bold,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Avalonia.Thickness(0, 0, 6, 0),
            IsVisible = item.HasError,
        };
        ThemeResources.Bind(_warning, TextBlock.ForegroundProperty, "WarningBrush");
        if (item.Error is not null)
        {
            ToolTip.SetTip(_warning, item.Error);
        }

        var text = new StackPanel
        {
            Spacing = 2,
            Children = { _name, _detail },
        };
        var right = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 4,
            VerticalAlignment = VerticalAlignment.Center,
            Children = { _warning, _badge },
        };
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        Grid.SetColumn(right, 1);
        grid.Children.Add(text);
        grid.Children.Add(right);
        Content = grid;

        AutomationProperties.SetName(
            this,
            string.Create(
                CultureInfo.InvariantCulture,
                $"{item.Name}, {item.UnreadCount} unread, {item.TotalCount} total"));
    }

    internal MailSourceItem Item { get; }

    internal string SourceName => _name.Text ?? string.Empty;

    internal string DetailText => _detail.Text ?? string.Empty;

    internal bool HasWarning => _warning.IsVisible;

    internal string? WarningText => ToolTip.GetTip(_warning) as string;

    internal bool IsBadgeVisible => _badge.IsVisible;

    internal Border Badge => _badge;

    internal TextBlock WarningIndicator => _warning;

    internal string BadgeText => _badgeText.Text ?? string.Empty;
}
