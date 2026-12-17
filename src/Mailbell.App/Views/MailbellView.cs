// SPDX-FileCopyrightText: 2026 Younes BENMOUSSA <younes.benmoussa@bit-crafts.com>
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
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
    private readonly Button _markReadButton;
    private readonly Button _markUnreadButton;
    private readonly Button _deleteButton;
    private readonly Button _restoreButton;
    private readonly Button _markAllButton;
    private readonly ToggleButton _showDeletedButton;
    private readonly StackPanel _toolbar;
    private readonly TextBlock _unreadText;
    private readonly TextBlock _statusText;
    private readonly Border _errorBanner;
    private readonly TextBlock _errorText;
    private readonly Grid _contentGrid;
    private readonly GridSplitter _splitter;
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
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(8, 8, 8, 0),
        };
        AutomationProperties.SetName(_search, "Search mail");
        _search.KeyDown += (_, args) =>
        {
            if (args.Key == Avalonia.Input.Key.Escape && _search.Text is { Length: > 0 })
            {
                _search.Text = string.Empty;
                args.Handled = true;
            }
        };
        _search.PropertyChanged += (_, args) =>
        {
            if (args.Property == TextBox.TextProperty && !_suspend)
            {
                SearchChanged?.Invoke(_search.Text ?? string.Empty);
            }
        };

        _refreshButton = CreateToolButton("MailbellIconRefresh", "Refresh mail", () => RefreshRequested?.Invoke());
        _refreshButton.IsEnabled = true;
        _markReadButton = CreateToolButton("MailbellIconMarkRead", "Mark read", () => RaiseForSelected(id => MarkReadRequested?.Invoke(id)));
        _markUnreadButton = CreateToolButton("MailbellIconMarkUnread", "Mark unread", () => RaiseForSelected(id => MarkUnreadRequested?.Invoke(id)));
        _deleteButton = CreateToolButton("MailbellIconDelete", "Hide message", () => RaiseForSelected(id => DeleteRequested?.Invoke(id)));
        _restoreButton = CreateToolButton("MailbellIconRestore", "Restore message", () => RaiseForSelected(id => RestoreRequested?.Invoke(id)));
        _markAllButton = CreateToolButton("MailbellIconMarkAllRead", "Mark all read", () => MarkAllReadRequested?.Invoke());
        _showDeletedButton = new ToggleButton
        {
            Content = CreateGlyph("MailbellIconShowDeleted"),
            IsEnabled = true,
        };
        _showDeletedButton.Classes.Add("tool");
        ToolTip.SetTip(_showDeletedButton, "Show hidden messages");
        AutomationProperties.SetName(_showDeletedButton, "Show hidden messages");
        _showDeletedButton.Click += (_, _) => ShowDeletedToggled?.Invoke();

        _toolbar = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 2,
            VerticalAlignment = VerticalAlignment.Center,
            Children =
            {
                _refreshButton,
                CreateSeparator(),
                _markReadButton,
                _markUnreadButton,
                CreateSeparator(),
                _deleteButton,
                _restoreButton,
                CreateSeparator(),
                _markAllButton,
                _showDeletedButton,
            },
        };
        AutomationProperties.SetName(_toolbar, "Mail actions");

        _statusText.Margin = new Thickness(12, 0, 0, 0);
        _statusText.TextTrimming = TextTrimming.CharacterEllipsis;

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
            Children = { _toolbar },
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
            Width = 240,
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

        var messageColumn = new Grid { RowDefinitions = new RowDefinitions("Auto,Auto,*") };
        Grid.SetRow(_search, 1);
        Grid.SetRow(messageRegion, 2);
        messageColumn.Children.Add(_compactSource);
        messageColumn.Children.Add(_search);
        messageColumn.Children.Add(messageRegion);

        var messageBorder = new Border
        {
            BorderThickness = new Thickness(0, 0, 1, 0),
            Child = messageColumn,
        };
        ThemeResources.Bind(messageBorder, Border.BorderBrushProperty, "BorderBrush");

        _reader = new ReaderPane();

        _splitter = new GridSplitter
        {
            ResizeDirection = GridResizeDirection.Columns,
            ResizeBehavior = GridResizeBehavior.PreviousAndNext,
            Background = Brushes.Transparent,
            VerticalAlignment = VerticalAlignment.Stretch,
        };
        AutomationProperties.SetName(_splitter, "Resize message list");

        _contentGrid = new Grid();
        _contentGrid.ColumnDefinitions.Add(new ColumnDefinition(new GridLength(240)));
        _contentGrid.ColumnDefinitions.Add(new ColumnDefinition(new GridLength(360)) { MinWidth = 220 });
        _contentGrid.ColumnDefinitions.Add(new ColumnDefinition(new GridLength(5)));
        _contentGrid.ColumnDefinitions.Add(new ColumnDefinition(new GridLength(1, GridUnitType.Star)) { MinWidth = 280 });
        Grid.SetColumn(messageBorder, 1);
        Grid.SetColumn(_splitter, 2);
        Grid.SetColumn(_reader, 3);
        _contentGrid.Children.Add(_sidebar);
        _contentGrid.Children.Add(messageBorder);
        _contentGrid.Children.Add(_splitter);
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

    public event Action<string>? MarkReadRequested;

    public event Action<string>? MarkUnreadRequested;

    public event Action<string>? DeleteRequested;

    public event Action<string>? RestoreRequested;

    public event Action? MarkAllReadRequested;

    public event Action? ShowDeletedToggled;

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

    internal bool IsSidebarVisible => _sidebar.IsVisible;

    internal bool IsCompactSourceVisible => _compactSource.IsVisible;

    internal Button MarkAllButton => _markAllButton;

    internal Button MarkReadButton => _markReadButton;

    internal Button MarkUnreadButton => _markUnreadButton;

    internal Button DeleteButton => _deleteButton;

    internal Button RestoreButton => _restoreButton;

    internal ToggleButton ShowDeletedButton => _showDeletedButton;

    internal StackPanel ActionToolbar => _toolbar;

    internal GridSplitter LayoutSplitter => _splitter;

    internal Grid ContentGrid => _contentGrid;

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
            UpdateToolbar(snapshot);
            _reader.Show(snapshot.Reader);

            if (snapshot.Messages.Count == 0)
            {
                if (!string.IsNullOrWhiteSpace(snapshot.SearchText))
                {
                    _messageEmpty.Configure(
                        "No matching messages",
                        "No message matches the current source and search filter.",
                        string.Empty);
                }
                else if (snapshot.SelectedSourcePath is not null)
                {
                    _messageEmpty.Configure(
                        "No messages in this source",
                        "No message matches the current source and filter.",
                        string.Empty);
                }
                else
                {
                    _messageEmpty.Configure(
                        "No local mail",
                        "Mailbell looked for /var/mail, ~/Mail, ~/mail, ~/mbox and ~/Mailbox. Use --source <path> to add an mbox file.",
                        string.Empty);
                }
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

    public void SetBusy(bool busy)
    {
    }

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
        _contentGrid.ColumnDefinitions[0].Width = new GridLength(compact ? 0 : 240);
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

    private void UpdateToolbar(MailboxViewSnapshot snapshot)
    {
        MailMessageItem? selected = null;
        if (snapshot.SelectedMessageId is { } selectedId)
        {
            selected = snapshot.Messages.FirstOrDefault(message =>
                string.Equals(message.Id, selectedId, StringComparison.Ordinal));
        }

        var active = selected is not null && !selected.IsDeleted;
        _markReadButton.IsEnabled = active && !selected!.IsRead;
        _markUnreadButton.IsEnabled = active && selected!.IsRead;
        _deleteButton.IsEnabled = active;
        _restoreButton.IsEnabled = selected is not null && selected.IsDeleted;
        _markAllButton.IsEnabled = snapshot.Messages.Any(static message => !message.IsRead && !message.IsDeleted);
        _showDeletedButton.IsChecked = snapshot.ShowDeleted;
    }

    private void RaiseForSelected(Action<string> raise)
    {
        if (_appliedMessageId is { Length: > 0 } id)
        {
            raise(id);
        }
    }

    private static Button CreateToolButton(string iconKey, string name, Action clicked)
    {
        var button = new Button
        {
            Content = CreateGlyph(iconKey),
            IsEnabled = false,
        };
        button.Classes.Add("tool");
        ToolTip.SetTip(button, name);
        AutomationProperties.SetName(button, name);
        button.Click += (_, _) => clicked();
        return button;
    }

    private static Avalonia.Controls.Shapes.Path CreateGlyph(string iconKey)
    {
        if (Application.Current?.TryFindResource(iconKey, out var value) != true || value is not Geometry geometry)
        {
            throw new InvalidOperationException(string.Concat("Missing toolbar glyph: ", iconKey));
        }

        var glyph = new Avalonia.Controls.Shapes.Path { Data = geometry };
        glyph.Classes.Add("icon");
        return glyph;
    }

    private static Border CreateSeparator()
    {
        var separator = new Border();
        separator.Classes.Add("toolSeparator");
        return separator;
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
