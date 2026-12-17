// SPDX-FileCopyrightText: 2026 Younes BENMOUSSA <younes.benmoussa@bit-crafts.com>
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Core.Mvp.Composition;
using Core.Mvp.Presentation;
using Core.Results;
using Core.UI.Adwaita;
using Core.UI.Controls;
using Mailbell.Core.Presentation;

namespace Mailbell.App.Views;

internal sealed class MailbellView : UserControl, IMailboxView
{
    private const double CompactWidth = 1_000;

    private readonly Border _sidebar;
    private readonly ListBox _sourceList;
    private readonly ComboBox _compactSource;
    private readonly ListBox _messageList;
    private readonly EmptyState _messageEmpty;
    private readonly ReaderPane _reader;
    private readonly TextBox _search;
    private readonly Button _refreshButton;
    private readonly Button _markAllButton;
    private readonly ProgressBar _progress;
    private readonly Border _progressSlot;
    private readonly TextBlock _unreadText;
    private readonly TextBlock _statusText;
    private readonly Border _errorBanner;
    private readonly TextBlock _errorText;
    private readonly Grid _contentGrid;
    private IViewHost? _host;
    private IReadOnlyList<MailSourceItem> _sources = [];
    private IReadOnlyList<MailMessageItem> _messages = [];
    private MailboxViewSnapshot? _snapshot;
    private string? _appliedSourcePath;
    private string? _appliedMessageId;
    private bool _suspend;

    internal MailbellView()
    {
        _unreadText = new TextBlock { Classes = { "heading" } };
        _statusText = new TextBlock { Classes = { "muted" }, VerticalAlignment = VerticalAlignment.Center };

        _search = new TextBox
        {
            PlaceholderText = "Search mail",
            Width = 240,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(16, 0, 0, 0),
        };
        AutomationProperties.SetName(_search, "Search mail");
        _search.PropertyChanged += (_, args) =>
        {
            if (args.Property == TextBox.TextProperty && !_suspend)
            {
                SearchChanged?.Invoke(_search.Text ?? string.Empty);
            }
        };

        _progress = new ProgressBar
        {
            IsIndeterminate = true,
            IsVisible = false,
            VerticalAlignment = VerticalAlignment.Center,
        };

        _refreshButton = new Button
        {
            Content = "Refresh",
            Classes = { "flat" },
            Margin = new Thickness(0, 0, 6, 0),
        };
        AutomationProperties.SetName(_refreshButton, "Refresh mail");
        _refreshButton.Click += (_, _) => RefreshRequested?.Invoke();

        _markAllButton = new Button
        {
            Content = "Mark all read",
            Classes = { "flat" },
            IsEnabled = false,
        };
        _markAllButton.Click += (_, _) => MarkAllReadRequested?.Invoke();

        _statusText.Margin = new Thickness(12, 0, 0, 0);
        _statusText.TextTrimming = TextTrimming.CharacterEllipsis;
        _refreshButton.Margin = new Thickness(0);
        _search.Margin = new Thickness(0, 0, 6, 0);

        var progressSlot = new Border
        {
            Width = 72,
            Height = 20,
            VerticalAlignment = VerticalAlignment.Center,
            Child = _progress,
        };
        _progressSlot = progressSlot;

        var left = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            VerticalAlignment = VerticalAlignment.Center,
            Children = { _unreadText, _statusText },
        };
        var right = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 6,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center,
            Children = { _search, progressSlot, _refreshButton, _markAllButton },
        };
        var toolbar = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,Auto"),
            Margin = new Thickness(16, 8),
        };
        Grid.SetColumn(right, 1);
        toolbar.Children.Add(left);
        toolbar.Children.Add(right);

        _errorText = new TextBlock { Classes = { "error" }, TextWrapping = TextWrapping.Wrap };
        _errorBanner = new Border
        {
            Background = ThemeResources.ResolveBrush("SurfaceRaisedBrush"),
            Padding = new Thickness(16, 6),
            IsVisible = false,
            Child = _errorText,
        };

        _sourceList = new ListBox();
        AutomationProperties.SetName(_sourceList, "Mail sources");
        _sourceList.SelectionChanged += (_, _) =>
        {
            if (_suspend)
            {
                return;
            }

            if (_sourceList.SelectedItem is SourceRowView row &&
                !string.Equals(row.Item.Path, _appliedSourcePath, StringComparison.Ordinal))
            {
                SourceSelected?.Invoke(row.Item.Path);
            }
        };

        var sourceHeading = new TextBlock
        {
            Text = "Sources",
            Classes = { "heading" },
            Margin = new Thickness(12, 12, 12, 6),
        };
        var sidebarContent = new Grid { RowDefinitions = new RowDefinitions("Auto,*") };
        Grid.SetRow(_sourceList, 1);
        sidebarContent.Children.Add(sourceHeading);
        sidebarContent.Children.Add(_sourceList);
        _sidebar = new Border
        {
            Width = 220,
            BorderThickness = new Thickness(0, 0, 1, 0),
            Child = sidebarContent,
        };
        ThemeResources.Bind(_sidebar, Border.BorderBrushProperty, "BorderBrush");

        _compactSource = new ComboBox
        {
            IsVisible = false,
            Margin = new Thickness(8, 8, 8, 0),
            HorizontalAlignment = HorizontalAlignment.Stretch,
        };
        AutomationProperties.SetName(_compactSource, "Mail source");
        _compactSource.SelectionChanged += (_, _) =>
        {
            if (_suspend)
            {
                return;
            }

            var index = _compactSource.SelectedIndex;
            if (index >= 0 &&
                index < _sources.Count &&
                !string.Equals(_sources[index].Path, _appliedSourcePath, StringComparison.Ordinal))
            {
                SourceSelected?.Invoke(_sources[index].Path);
            }
        };

        _messageList = new ListBox();
        AutomationProperties.SetName(_messageList, "Messages");
        _messageList.SelectionChanged += (_, _) =>
        {
            if (_suspend)
            {
                return;
            }

            if (_messageList.SelectedItem is MessageRowView row &&
                !string.Equals(row.MessageId, _appliedMessageId, StringComparison.Ordinal))
            {
                MessageSelected?.Invoke(row.MessageId);
            }
        };

        _messageEmpty = new EmptyState();
        _messageEmpty.Configure(
            "No local mail",
            "Mailbell found no readable mbox in the default sources.",
            string.Empty);

        var messageRegion = new Grid();
        messageRegion.Children.Add(_messageList);
        messageRegion.Children.Add(_messageEmpty);

        var messageColumn = new Grid { RowDefinitions = new RowDefinitions("Auto,*") };
        Grid.SetRow(messageRegion, 1);
        messageColumn.Children.Add(_compactSource);
        messageColumn.Children.Add(messageRegion);

        var messageBorder = new Border
        {
            BorderThickness = new Thickness(0, 0, 1, 0),
            Child = messageColumn,
        };
        ThemeResources.Bind(messageBorder, Border.BorderBrushProperty, "BorderBrush");

        _reader = new ReaderPane();
        _reader.MarkUnreadRequested += id => MarkUnreadRequested?.Invoke(id);

        _contentGrid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("220,360,*"),
        };
        Grid.SetColumn(messageBorder, 1);
        Grid.SetColumn(_reader, 2);
        _contentGrid.Children.Add(_sidebar);
        _contentGrid.Children.Add(messageBorder);
        _contentGrid.Children.Add(_reader);

        var root = new Grid
        {
            RowDefinitions = new RowDefinitions("Auto,Auto,*"),
        };
        Grid.SetRow(_errorBanner, 1);
        Grid.SetRow(_contentGrid, 2);
        root.Children.Add(toolbar);
        root.Children.Add(_errorBanner);
        root.Children.Add(_contentGrid);
        ThemeResources.Bind(root, BackgroundProperty, "BackgroundBrush");
        Content = root;

        SizeChanged += (_, _) => ApplyLayout(Bounds.Width);
    }

    public event Action? RefreshRequested;

    public event Action<string?>? SourceSelected;

    public event Action<string?>? MessageSelected;

    public event Action<string>? SearchChanged;

    public event Action<string>? MarkUnreadRequested;

    public event Action? MarkAllReadRequested;

    internal IReadOnlyList<SourceRowView> SourceRows =>
        [.. _sourceList.Items.OfType<SourceRowView>()];

    internal IReadOnlyList<MessageRowView> MessageRows =>
        [.. _messageList.Items.OfType<MessageRowView>()];

    internal ReaderPane Reader => _reader;

    internal TextBox SearchBox => _search;

    internal string UnreadText => _unreadText.Text ?? string.Empty;

    internal string StatusText => _statusText.Text ?? string.Empty;

    internal string ErrorText => _errorText.Text ?? string.Empty;

    internal bool IsErrorVisible => _errorBanner.IsVisible;

    internal bool IsProgressVisible => _progress.IsVisible;

    internal bool IsSidebarVisible => _sidebar.IsVisible;

    internal bool IsCompactSourceVisible => _compactSource.IsVisible;

    internal Button MarkAllButton => _markAllButton;

    internal Border ProgressSlot => _progressSlot;

    internal Button RefreshButton => _refreshButton;

    internal ListBox SourceList => _sourceList;

    internal ListBox MessageList => _messageList;

    internal ComboBox CompactSource => _compactSource;

    internal string? CurrentSnapshotSourcePath => _snapshot?.SelectedSourcePath;

    internal string? CurrentSelectedMessageId => _snapshot?.SelectedMessageId;

    internal EmptyState MessageEmpty => _messageEmpty;

    internal void AttachHost(IViewHost host)
    {
        ArgumentNullException.ThrowIfNull(host);
        _host = host;
    }

    public void ShowSnapshot(MailboxViewSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);

        var sourcesChanged = !_sources.SequenceEqual(snapshot.Sources);
        var messagesChanged = !_messages.SequenceEqual(snapshot.Messages);
        _snapshot = snapshot;
        _sources = snapshot.Sources;
        _messages = snapshot.Messages;
        _appliedSourcePath = snapshot.SelectedSourcePath;
        _appliedMessageId = snapshot.SelectedMessageId;
        _suspend = true;
        try
        {
            if (sourcesChanged)
            {
                PopulateSources(snapshot.SelectedSourcePath);
            }
            else
            {
                SyncSourceSelection(snapshot.SelectedSourcePath);
            }

            if (messagesChanged)
            {
                PopulateMessages(snapshot.SelectedMessageId);
            }
            else
            {
                SyncMessageSelection(snapshot.SelectedMessageId);
            }

            if (!string.Equals(_search.Text, snapshot.SearchText, StringComparison.Ordinal))
            {
                _search.Text = snapshot.SearchText;
            }

            _unreadText.Text = string.Create(
                CultureInfo.InvariantCulture,
                $"{snapshot.UnreadCount} unread \u00b7 {snapshot.TotalCount} total");
            _statusText.Text = snapshot.StatusText;
            _markAllButton.IsEnabled = snapshot.Messages.Any(static message => !message.IsRead);
            _reader.Show(snapshot.Reader);

            if (snapshot.Messages.Count == 0)
            {
                _messageEmpty.Configure(
                    "No local mail",
                    snapshot.Sources.Count <= 1
                        ? "Mailbell looked for /var/mail, ~/Mail, ~/mail, ~/mbox and ~/Mailbox. Use --source <path> to add an mbox file."
                        : "No message matches the current source and search filter.",
                    string.Empty);
            }

            _messageEmpty.IsVisible = snapshot.Messages.Count == 0;
            _messageList.IsVisible = snapshot.Messages.Count > 0;

            ApplyError(snapshot.Error);
        }
        finally
        {
            _suspend = false;
        }

        PublishHost(snapshot);
    }

    public void SetBusy(bool busy) => _progress.IsVisible = busy;

    public void ShowError(CoreError error)
    {
        ArgumentNullException.ThrowIfNull(error);
        SetError(error.Message);
    }

    public void SetError(string? message)
    {
        ApplyError(message);
        if (_snapshot is { } snapshot)
        {
            PublishHost(snapshot with { Error = message });
        }
    }

    public void HandleCommand(string id)
    {
        ArgumentNullException.ThrowIfNull(id);

        switch (id)
        {
            case "refresh":
                RefreshRequested?.Invoke();
                break;
            case "mark-all-read":
                MarkAllReadRequested?.Invoke();
                break;
            case "focus-search":
                _search.Focus();
                break;
            default:
                break;
        }
    }

    internal void ApplyLayout(double width)
    {
        if (width <= 0)
        {
            return;
        }

        var compact = width < CompactWidth;
        _sidebar.IsVisible = !compact;
        _compactSource.IsVisible = compact;
        _contentGrid.ColumnDefinitions = compact
            ? new ColumnDefinitions("0,360,*")
            : new ColumnDefinitions("220,360,*");
    }

    private void PopulateSources(string? selectedPath)
    {
        _sourceList.SelectedIndex = -1;
        _compactSource.SelectedIndex = -1;
        _sourceList.Items.Clear();
        _compactSource.Items.Clear();

        foreach (var source in _sources)
        {
            _sourceList.Items.Add(new SourceRowView(source));
            _compactSource.Items.Add(source.UnreadCount > 0
                ? string.Create(CultureInfo.InvariantCulture, $"{source.Name} ({source.UnreadCount})")
                : source.Name);
        }

        var selectedIndex = SourceIndex(selectedPath);
        _sourceList.SelectedIndex = selectedIndex;
        _compactSource.SelectedIndex = selectedIndex;
    }

    private void SyncSourceSelection(string? selectedPath)
    {
        var selectedIndex = SourceIndex(selectedPath);
        if (_sourceList.SelectedIndex != selectedIndex)
        {
            _sourceList.SelectedIndex = selectedIndex;
        }

        if (_compactSource.SelectedIndex != selectedIndex)
        {
            _compactSource.SelectedIndex = selectedIndex;
        }
    }

    private int SourceIndex(string? selectedPath)
    {
        if (_sources.Count == 0)
        {
            return -1;
        }

        for (var index = 0; index < _sources.Count; index++)
        {
            if (string.Equals(_sources[index].Path, selectedPath, StringComparison.Ordinal))
            {
                return index;
            }
        }

        return 0;
    }

    private void PopulateMessages(string? selectedMessageId)
    {
        _messageList.SelectedIndex = -1;
        _messageList.Items.Clear();
        foreach (var message in _messages)
        {
            _messageList.Items.Add(new MessageRowView(message));
        }

        _messageList.SelectedIndex = MessageIndex(selectedMessageId);
    }

    private void SyncMessageSelection(string? selectedMessageId)
    {
        var selectedIndex = MessageIndex(selectedMessageId);
        if (_messageList.SelectedIndex != selectedIndex)
        {
            _messageList.SelectedIndex = selectedIndex;
        }
    }

    private int MessageIndex(string? selectedMessageId)
    {
        if (selectedMessageId is null)
        {
            return -1;
        }

        for (var index = 0; index < _messages.Count; index++)
        {
            if (string.Equals(_messages[index].Id, selectedMessageId, StringComparison.Ordinal))
            {
                return index;
            }
        }

        return -1;
    }

    private void ApplyError(string? message)
    {
        _errorBanner.IsVisible = !string.IsNullOrWhiteSpace(message);
        _errorText.Text = message ?? string.Empty;
    }

    private void PublishHost(MailboxViewSnapshot snapshot)
    {
        if (_host is null)
        {
            return;
        }

        var subtitle = string.IsNullOrWhiteSpace(snapshot.Error)
            ? snapshot.StatusText
            : snapshot.Error;
        _host.SetSnapshot(new ShellSnapshot(
            "Mailbell",
            subtitle ?? string.Empty,
            CommandSet.Empty));
    }
}
