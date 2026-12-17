// SPDX-FileCopyrightText: 2026 Younes BENMOUSSA <younes.benmoussa@bit-crafts.com>
// SPDX-License-Identifier: GPL-3.0-or-later

using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Mailbell.Core.Presentation;

namespace Mailbell.App.Views;

internal sealed class ReaderPane : UserControl
{
    private readonly Grid _content;
    private readonly TextBlock _placeholder;
    private readonly TextBlock _subject;
    private readonly TextBlock _from;
    private readonly TextBlock _to;
    private readonly TextBlock _date;
    private readonly TextBlock _attachments;
    private readonly TextBox _body;
    private readonly Button _markUnread;
    private string? _messageId;

    internal ReaderPane()
    {
        _subject = new TextBlock
        {
            Classes = { "heading" },
            FontSize = 18,
            TextWrapping = TextWrapping.Wrap,
        };
        _from = new TextBlock { TextWrapping = TextWrapping.Wrap };
        _to = new TextBlock { TextWrapping = TextWrapping.Wrap, Classes = { "muted" } };
        _date = new TextBlock { Classes = { "muted" } };
        _attachments = new TextBlock
        {
            Classes = { "muted" },
            TextWrapping = TextWrapping.Wrap,
            IsVisible = false,
        };
        _body = new TextBox
        {
            IsReadOnly = true,
            AcceptsReturn = true,
            TextWrapping = TextWrapping.Wrap,
            Classes = { "editor" },
            MinHeight = 200,
        };
        AutomationProperties.SetName(_body, "Message body");

        _markUnread = new Button
        {
            Content = "Mark unread",
            Classes = { "flat", "tool", "text" },
            HorizontalAlignment = HorizontalAlignment.Right,
            IsVisible = false,
        };
        _markUnread.Click += (_, _) =>
        {
            if (_messageId is { } id)
            {
                MarkUnreadRequested?.Invoke(id);
            }
        };

        var header = new StackPanel
        {
            Spacing = 4,
            Margin = new Thickness(0, 0, 0, 12),
            Children = { _subject, _from, _to, _date, _attachments },
        };
        var top = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        Grid.SetColumn(_markUnread, 1);
        top.Children.Add(header);
        top.Children.Add(_markUnread);

        _content = new Grid
        {
            RowDefinitions = new RowDefinitions("Auto,*"),
            Margin = new Thickness(24),
            IsVisible = false,
        };
        Grid.SetRow(_body, 1);
        _content.Children.Add(top);
        _content.Children.Add(_body);

        _placeholder = new TextBlock
        {
            Text = "Select a message to read it.",
            Classes = { "muted" },
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };

        var root = new Grid();
        root.Children.Add(_content);
        root.Children.Add(_placeholder);
        Content = root;
    }

    internal event Action<string>? MarkUnreadRequested;

    internal bool HasReader => _content.IsVisible;

    internal string SubjectText => _subject.Text ?? string.Empty;

    internal string BodyText => _body.Text ?? string.Empty;

    internal string AttachmentsText => _attachments.Text ?? string.Empty;

    internal bool AttachmentsVisible => _attachments.IsVisible;

    internal Button MarkUnreadButton => _markUnread;

    internal void Show(MailReaderModel? model)
    {
        if (model is null)
        {
            _messageId = null;
            _content.IsVisible = false;
            _placeholder.IsVisible = true;
            _markUnread.IsVisible = false;
            return;
        }

        _messageId = model.Id;
        _subject.Text = model.Subject;
        _from.Text = string.Concat("From: ", model.From);
        _to.Text = string.Concat("To: ", model.To);
        _date.Text = model.DateText;
        _body.Text = model.Body;
        var hasAttachments = model.Attachments.Count > 0;
        _attachments.IsVisible = hasAttachments;
        _attachments.Text = hasAttachments
            ? string.Concat("Attachments: ", string.Join(", ", model.Attachments))
            : string.Empty;
        _markUnread.IsVisible = true;
        _placeholder.IsVisible = false;
        _content.IsVisible = true;
    }
}
