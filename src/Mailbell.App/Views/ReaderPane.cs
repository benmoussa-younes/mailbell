// SPDX-FileCopyrightText: 2026 Younes BENMOUSSA <younes.benmoussa@bit-crafts.com>
// SPDX-License-Identifier: GPL-3.0-or-later

using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.VisualTree;
using Mailbell.Core.Presentation;

namespace Mailbell.App.Views;

internal sealed class ReaderPane : UserControl
{
    private const int ChunkLineCount = 80;

    private const int ChunkMaxChars = 16 * 1024;

    private readonly Grid _content;
    private readonly TextBlock _placeholder;
    private readonly TextBlock _subject;
    private readonly TextBlock _from;
    private readonly TextBlock _to;
    private readonly TextBlock _date;
    private readonly TextBlock _attachments;
    private readonly ItemsControl _bodyItems;
    private readonly ScrollViewer _bodyScroll;
    private readonly Button _back;
    private List<string> _bodyChunks = [];
    private string _bodyText = string.Empty;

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
        _bodyItems = new ItemsControl
        {
            ItemTemplate = new FuncDataTemplate<string>((text, _) => text is null ? new Panel() : CreateBodyBlock(text)),
            ItemsPanel = new FuncTemplate<Panel?>(static () => new VirtualizingStackPanel()),
        };
        AutomationProperties.SetName(_bodyItems, "Message body");
        _bodyScroll = new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            MinHeight = 200,
            Content = _bodyItems,
        };

        _back = new Button
        {
            Content = "Back",
            Classes = { "flat" },
            HorizontalAlignment = HorizontalAlignment.Left,
            IsVisible = false,
        };
        AutomationProperties.SetName(_back, "Back to messages");
        _back.Click += (_, _) => BackRequested?.Invoke();

        var header = new StackPanel
        {
            Spacing = 4,
            Margin = new Thickness(0, 0, 0, 12),
            Children = { _back, _subject, _from, _to, _date, _attachments },
        };

        _content = new Grid
        {
            RowDefinitions = new RowDefinitions("Auto,*"),
            Margin = new Thickness(24),
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Stretch,
            IsVisible = false,
        };
        Grid.SetRow(_bodyScroll, 1);
        _content.Children.Add(header);
        _content.Children.Add(_bodyScroll);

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

    internal bool ContentStretched => _content.HorizontalAlignment == HorizontalAlignment.Stretch;

    internal Button BackButton => _back;

    internal event Action? BackRequested;

    internal void SetBackVisible(bool visible) => _back.IsVisible = visible;

    internal bool HasReader => _content.IsVisible;

    internal string SubjectText => _subject.Text ?? string.Empty;

    internal string BodyText => _bodyText;

    internal ScrollViewer BodyScrollViewer => _bodyScroll;

    internal int RealizedBodyChunkCount => _bodyItems.GetVisualDescendants().OfType<SelectableTextBlock>().Count();

    internal int BodyChunkCount => _bodyChunks.Count;

    internal int MaxBodyChunkLength => _bodyChunks.Count == 0 ? 0 : _bodyChunks.Max(static chunk => chunk.Length);

    internal string AttachmentsText => _attachments.Text ?? string.Empty;

    internal bool AttachmentsVisible => _attachments.IsVisible;

    internal void Show(MailReaderModel? model)
    {
        _bodyScroll.Offset = default;
        if (model is null)
        {
            _subject.Text = string.Empty;
            _from.Text = string.Empty;
            _to.Text = string.Empty;
            _date.Text = string.Empty;
            _bodyText = string.Empty;
            _bodyChunks = [];
            _bodyItems.ItemsSource = null;
            _attachments.Text = string.Empty;
            _attachments.IsVisible = false;
            _content.IsVisible = false;
            _placeholder.IsVisible = true;
            return;
        }

        _subject.Text = model.Subject;
        _from.Text = string.Concat("From: ", model.From);
        _to.Text = string.Concat("To: ", model.To);
        _date.Text = model.DateText;
        _bodyText = model.Body;
        _bodyChunks = SplitBody(model.Body);
        _bodyItems.ItemsSource = _bodyChunks;
        _bodyScroll.Offset = default;
        var hasAttachments = model.Attachments.Count > 0;
        _attachments.IsVisible = hasAttachments;
        _attachments.Text = hasAttachments
            ? string.Concat("Attachments: ", string.Join(", ", model.Attachments))
            : string.Empty;
        _placeholder.IsVisible = false;
        _content.IsVisible = true;
    }

    private static SelectableTextBlock CreateBodyBlock(string text)
    {
        var block = new SelectableTextBlock
        {
            Text = text,
            TextWrapping = TextWrapping.Wrap,
            Classes = { "editor" },
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Top,
        };
        AutomationProperties.SetName(block, "Message body");
        return block;
    }

    private static List<string> SplitBody(string body)
    {
        if (body.Length == 0)
        {
            return [string.Empty];
        }

        var chunks = new List<string>();
        var lines = new List<string>();
        var chunkChars = 0;

        void Flush()
        {
            if (lines.Count == 0)
            {
                return;
            }

            chunks.Add(string.Join('\n', lines));
            lines.Clear();
            chunkChars = 0;
        }

        var position = 0;
        while (position < body.Length)
        {
            var newline = body.IndexOf('\n', position);
            var lineEnd = newline < 0 ? body.Length : newline;
            var lineLength = lineEnd - position;
            if (lineLength > ChunkMaxChars)
            {
                Flush();
                var linePosition = position;
                while (lineEnd - linePosition > ChunkMaxChars)
                {
                    chunks.Add(body.Substring(linePosition, ChunkMaxChars));
                    linePosition += ChunkMaxChars;
                }

                if (linePosition < lineEnd)
                {
                    lines.Add(body[linePosition..lineEnd]);
                    chunkChars = lineEnd - linePosition;
                }
            }
            else
            {
                var separator = lines.Count == 0 ? 0 : 1;
                if (lines.Count >= ChunkLineCount || chunkChars + separator + lineLength > ChunkMaxChars)
                {
                    Flush();
                    separator = 0;
                }

                lines.Add(body[position..lineEnd]);
                chunkChars += separator + lineLength;
            }

            if (newline < 0)
            {
                break;
            }

            position = newline + 1;
        }

        Flush();
        if (chunks.Count == 0)
        {
            chunks.Add(string.Empty);
        }

        return chunks;
    }
}
