// SPDX-FileCopyrightText: 2026 Younes BENMOUSSA <younes.benmoussa@bit-crafts.com>
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Interactivity;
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
    private const double NarrowWidth = 860;

    private readonly ComboBox _sourceSelector;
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
    private readonly Button _selectAllButton;
    private readonly Button _deselectAllButton;
    private readonly StackPanel _toolbar;
    private readonly Border _messageBorder;
    private readonly Border _undoBanner;
    private readonly TextBlock _undoText;
    private readonly Button _undoButton;
    private readonly TextBlock _unreadText;
    private readonly TextBlock _statusText;
    private readonly Border _errorBanner;
    private readonly TextBlock _errorText;
    private readonly Grid _contentGrid;
    private readonly GridSplitter _splitter;
    private IViewHost? _host;
    private IReadOnlyList<MailMessageItem> _messages = [];
    private IReadOnlyList<MailSourceItem> _sourceItems = [];
    private MailboxViewSnapshot? _snapshot;
    private string? _appliedSourcePath;
    private string? _appliedMessageId;
    private bool _suspend;
    private double _lastWidth;
    private double _messageWidth = 480;

    internal MailbellView()
    {
        _unreadText = new TextBlock { Classes = { "heading" } };
        _statusText = new TextBlock { Classes = { "muted" }, VerticalAlignment = VerticalAlignment.Center };

        _sourceSelector = new ComboBox
        {
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Margin = new Thickness(8, 8, 8, 0),
            ItemTemplate = new FuncDataTemplate<MailSourceItem>((item, _) => item is null ? new Panel() : new SourceRowView(item)),
        };
        AutomationProperties.SetName(_sourceSelector, "Mail source");
        _sourceSelector.SelectionChanged += (_, _) =>
        {
            if (_suspend || _sourceSelector.SelectedItem is not MailSourceItem item)
            {
                return;
            }

            SourceSelected?.Invoke(item.IsAll ? null : item.Path);
        };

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
        _markReadButton = CreateToolButton("MailbellIconMarkRead", "Mark read", () => RaiseForSelected(ids => MarkReadRequested?.Invoke(ids)));
        _markUnreadButton = CreateToolButton("MailbellIconMarkUnread", "Mark unread", () => RaiseForSelected(ids => MarkUnreadRequested?.Invoke(ids)));
        _deleteButton = CreateToolButton("MailbellIconDelete", "Hide message", () => RaiseForSelected(ids => DeleteRequested?.Invoke(ids)));
        _restoreButton = CreateToolButton("MailbellIconRestore", "Restore message", () => RaiseForSelected(ids => RestoreRequested?.Invoke(ids)));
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
        _selectAllButton = new Button { Content = "Select all", Classes = { "flat" } };
        AutomationProperties.SetName(_selectAllButton, "Select all messages");
        ToolTip.SetTip(_selectAllButton, "Select all messages");
        _selectAllButton.Click += (_, _) => SelectAllMessages();
        _deselectAllButton = new Button { Content = "Deselect all", Classes = { "flat" } };
        AutomationProperties.SetName(_deselectAllButton, "Deselect all messages");
        ToolTip.SetTip(_deselectAllButton, "Deselect all messages");
        _deselectAllButton.Click += (_, _) => DeselectAllMessages();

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
        _undoText = new TextBlock { VerticalAlignment = VerticalAlignment.Center, Classes = { "muted" } };
        _undoButton = new Button { Content = "Undo", Classes = { "flat" } };
        AutomationProperties.SetName(_undoButton, "Undo");
        _undoButton.Click += (_, _) => UndoRequested?.Invoke();
        _undoBanner = new Border
        {
            IsVisible = false,
            Child = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 8,
                Children = { _undoText, _undoButton },
            },
        };
        var footer = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,Auto"),
            Margin = new Thickness(16, 6),
        };
        Grid.SetColumn(_undoBanner, 1);
        footer.Children.Add(left);
        footer.Children.Add(_undoBanner);

        _errorText = new TextBlock { Classes = { "error" }, TextWrapping = TextWrapping.Wrap };
        _errorBanner = new Border
        {
            Padding = new Thickness(16, 6),
            IsVisible = false,
            Child = _errorText,
        };
        ThemeResources.Bind(_errorBanner, Border.BackgroundProperty, "SurfaceRaisedBrush");

        _messageList = new ListBox
        {
            SelectionMode = SelectionMode.Multiple,
            ItemTemplate = new FuncDataTemplate<MailMessageItem>((item, _) => item is null ? new Panel() : new MessageRowView(item)),
            ItemsPanel = new FuncTemplate<Panel?>(static () => new VirtualizingStackPanel()),
        };
        AutomationProperties.SetName(_messageList, "Messages");
        _messageList.SelectionChanged += (_, args) =>
        {
            if (_suspend)
            {
                return;
            }

            if (args.AddedItems.OfType<MailMessageItem>().LastOrDefault() is { } item &&
                !string.Equals(item.Id, _appliedMessageId, StringComparison.Ordinal))
            {
                MessageSelected?.Invoke(item.Id);
            }
        };

        _messageEmpty = new EmptyState();
        _messageEmpty.Configure(
            "No local mail",
            "Mail Bell found no readable mbox or Maildir in the default sources.",
            string.Empty);

        var messageRegion = new Grid();
        messageRegion.Children.Add(_messageList);
        messageRegion.Children.Add(_messageEmpty);

        var messageColumn = new Grid { RowDefinitions = new RowDefinitions("Auto,Auto,Auto,Auto,*") };
        var selectRow = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 4,
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(8, 0, 8, 4),
            Children = { _selectAllButton, _deselectAllButton },
        };
        var actionRow = new Border
        {
            Padding = new Thickness(8, 4, 8, 2),
            Child = _toolbar,
        };
        Grid.SetRow(_sourceSelector, 0);
        Grid.SetRow(_search, 1);
        Grid.SetRow(actionRow, 2);
        Grid.SetRow(selectRow, 3);
        Grid.SetRow(messageRegion, 4);
        messageColumn.Children.Add(_sourceSelector);
        messageColumn.Children.Add(_search);
        messageColumn.Children.Add(actionRow);
        messageColumn.Children.Add(selectRow);
        messageColumn.Children.Add(messageRegion);

        _messageBorder = new Border
        {
            BorderThickness = new Thickness(0, 0, 1, 0),
            Child = messageColumn,
        };
        ThemeResources.Bind(_messageBorder, Border.BorderBrushProperty, "BorderBrush");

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
        _contentGrid.ColumnDefinitions.Add(new ColumnDefinition(new GridLength(480)) { MinWidth = 360 });
        _contentGrid.ColumnDefinitions.Add(new ColumnDefinition(new GridLength(5)));
        _contentGrid.ColumnDefinitions.Add(new ColumnDefinition(new GridLength(1, GridUnitType.Star)) { MinWidth = 280 });
        Grid.SetColumn(_messageBorder, 0);
        Grid.SetColumn(_splitter, 1);
        Grid.SetColumn(_reader, 2);
        _contentGrid.Children.Add(_messageBorder);
        _contentGrid.Children.Add(_splitter);
        _contentGrid.Children.Add(_reader);

        var root = new Grid
        {
            RowDefinitions = new RowDefinitions("Auto,*,Auto"),
        };
        Grid.SetRow(_errorBanner, 0);
        Grid.SetRow(_contentGrid, 1);
        Grid.SetRow(footer, 2);
        root.Children.Add(_errorBanner);
        root.Children.Add(_contentGrid);
        root.Children.Add(footer);
        ThemeResources.Bind(root, BackgroundProperty, "BackgroundBrush");
        Content = root;

        _reader.BackRequested += () => MessageSelected?.Invoke(null);
        SizeChanged += (_, _) => ApplyLayout(Bounds.Width);
        AddHandler(KeyDownEvent, OnKeyDown, RoutingStrategies.Tunnel);
    }

    public event Action? RefreshRequested;

    public event Action<string?>? SourceSelected;

    public event Action<string?>? MessageSelected;

    public event Action<string>? SearchChanged;

    public event Action<IReadOnlyList<string>>? MarkReadRequested;

    public event Action<IReadOnlyList<string>>? MarkUnreadRequested;

    public event Action<IReadOnlyList<string>>? DeleteRequested;

    public event Action<IReadOnlyList<string>>? RestoreRequested;

    public event Action? MarkAllReadRequested;

    public event Action? ShowDeletedToggled;

    public event Action? UndoRequested;

    internal IReadOnlyList<MailMessageItem> MessageItems => _messages;

    internal IReadOnlyList<MessageRowView> MessageRows =>
        [.. _messages.Select(static item => new MessageRowView(item))];

    internal ReaderPane Reader => _reader;

    internal ComboBox SourceSelector => _sourceSelector;

    internal TextBox SearchBox => _search;

    internal string UnreadText => _unreadText.Text ?? string.Empty;

    internal string StatusText => _statusText.Text ?? string.Empty;

    internal string ErrorText => _errorText.Text ?? string.Empty;

    internal bool IsErrorVisible => _errorBanner.IsVisible;

    internal Border ErrorBanner => _errorBanner;

    internal Button MarkAllButton => _markAllButton;

    internal Button MarkReadButton => _markReadButton;

    internal Button MarkUnreadButton => _markUnreadButton;

    internal Button DeleteButton => _deleteButton;

    internal Button RestoreButton => _restoreButton;

    internal ToggleButton ShowDeletedButton => _showDeletedButton;

    internal Button SelectAllButton => _selectAllButton;

    internal Button DeselectAllButton => _deselectAllButton;

    internal StackPanel ActionToolbar => _toolbar;

    internal GridSplitter LayoutSplitter => _splitter;

    internal Grid ContentGrid => _contentGrid;

    internal Button RefreshButton => _refreshButton;

    internal ListBox MessageList => _messageList;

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

        var messagesChanged = !_messages.SequenceEqual(snapshot.Messages);
        var sourcesChanged = !_sourceItems.SequenceEqual(snapshot.Sources);
        _snapshot = snapshot;
        _messages = snapshot.Messages;
        _sourceItems = snapshot.Sources;
        _appliedSourcePath = snapshot.SelectedSourcePath;
        _appliedMessageId = snapshot.SelectedMessageId;
        _suspend = true;
        try
        {
            if (sourcesChanged)
            {
                _sourceSelector.ItemsSource = snapshot.Sources;
            }

            var selectedSource = snapshot.Sources.FirstOrDefault(source =>
                snapshot.SelectedSourcePath is null
                    ? source.IsAll
                    : string.Equals(source.Path, snapshot.SelectedSourcePath, StringComparison.Ordinal));
            if (!Equals(_sourceSelector.SelectedItem, selectedSource))
            {
                _sourceSelector.SelectedItem = selectedSource;
            }

            if (messagesChanged)
            {
                _messageList.ItemsSource = snapshot.Messages;
                _messageList.SelectedIndex = MessageIndex(snapshot.SelectedMessageId);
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
                        "No message matches the current search filter.",
                        string.Empty);
                }
                else
                {
                    _messageEmpty.Configure(
                        "No local mail",
                        "Mail Bell looked for /var/mail, ~/Mail, ~/mail, ~/mbox, ~/Mailbox and Maildir.",
                        string.Empty);
                }
            }

            _messageEmpty.IsVisible = snapshot.Messages.Count == 0;
            _messageList.IsVisible = snapshot.Messages.Count > 0;

            ApplyError(snapshot.Error);
            _undoBanner.IsVisible = !string.IsNullOrWhiteSpace(snapshot.UndoLabel);
            _undoText.Text = snapshot.UndoLabel ?? string.Empty;
            ApplyLayout(_lastWidth > 0 ? _lastWidth : Bounds.Width);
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

        _lastWidth = width;
        var current = _contentGrid.ColumnDefinitions[0].Width;
        if (current.IsAbsolute && current.Value > 0)
        {
            _messageWidth = current.Value;
        }

        var narrow = width < NarrowWidth;
        if (narrow)
        {
            var showReader = _snapshot?.Reader is not null;
            _contentGrid.ColumnDefinitions[0].MinWidth = showReader ? 0 : 360;
            _contentGrid.ColumnDefinitions[2].MinWidth = showReader ? 280 : 0;
            _contentGrid.ColumnDefinitions[0].Width = new GridLength(showReader ? 0 : 1, showReader ? GridUnitType.Pixel : GridUnitType.Star);
            _contentGrid.ColumnDefinitions[1].Width = new GridLength(0);
            _contentGrid.ColumnDefinitions[2].Width = new GridLength(showReader ? 1 : 0, showReader ? GridUnitType.Star : GridUnitType.Pixel);
            _messageBorder.IsVisible = !showReader;
            _reader.IsVisible = showReader;
            _reader.SetBackVisible(showReader);
            return;
        }

        _contentGrid.ColumnDefinitions[0].MinWidth = 360;
        _contentGrid.ColumnDefinitions[2].MinWidth = 280;
        _contentGrid.ColumnDefinitions[0].Width = new GridLength(_messageWidth, GridUnitType.Pixel);
        _contentGrid.ColumnDefinitions[1].Width = new GridLength(5);
        _contentGrid.ColumnDefinitions[2].Width = new GridLength(1, GridUnitType.Star);
        _messageBorder.IsVisible = true;
        _reader.IsVisible = true;
        _reader.SetBackVisible(false);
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
        var selectedIds = SelectedMessageIds();
        if (selectedIds.Count == 0 && snapshot.SelectedMessageId is { Length: > 0 } selectedId)
        {
            selectedIds = [selectedId];
        }

        var selectedSet = selectedIds.ToHashSet(StringComparer.Ordinal);
        var selected = snapshot.Messages.Where(message => selectedSet.Contains(message.Id)).ToArray();
        _markReadButton.IsEnabled = selected.Any(static message => !message.IsDeleted && !message.IsRead);
        _markUnreadButton.IsEnabled = selected.Any(static message => !message.IsDeleted && message.IsRead);
        _deleteButton.IsEnabled = selected.Any(static message => !message.IsDeleted);
        _restoreButton.IsEnabled = selected.Any(static message => message.IsDeleted);
        _markAllButton.IsEnabled = snapshot.Messages.Any(static message => !message.IsRead && !message.IsDeleted);
        _showDeletedButton.IsChecked = snapshot.ShowDeleted;
        _selectAllButton.IsEnabled = snapshot.Messages.Count > 0;
        _deselectAllButton.IsEnabled = snapshot.Messages.Count > 0;
    }

    private IReadOnlyList<string> SelectedMessageIds() =>
        _messageList.SelectedItems is { } items
            ? [.. items.OfType<MailMessageItem>().Select(static item => item.Id)]
            : [];

    private void SelectAllMessages()
    {
        _suspend = true;
        try
        {
            _messageList.SelectAll();
        }
        finally
        {
            _suspend = false;
        }

        if (_snapshot is not null)
        {
            UpdateToolbar(_snapshot);
        }
    }

    private void DeselectAllMessages()
    {
        _suspend = true;
        try
        {
            _messageList.UnselectAll();
        }
        finally
        {
            _suspend = false;
        }

        MessageSelected?.Invoke(null);
        if (_snapshot is not null)
        {
            UpdateToolbar(_snapshot);
        }
    }

    internal bool IsUndoVisible => _undoBanner.IsVisible;

    internal Button UndoButton => _undoButton;

    internal string UndoText => _undoText.Text ?? string.Empty;

    internal bool IsReaderVisible => _reader.IsVisible;

    internal void OnKeyDown(object? sender, KeyEventArgs args)
    {
        if (args.KeyModifiers == KeyModifiers.Control && args.Key == Key.F)
        {
            _search.Focus();
            args.Handled = true;
            return;
        }

        if (args.Key == Key.Escape)
        {
            if (_search.Text is { Length: > 0 })
            {
                _search.Text = string.Empty;
                args.Handled = true;
                return;
            }

            if (_reader.IsVisible && _lastWidth < NarrowWidth && _snapshot?.Reader is not null)
            {
                MessageSelected?.Invoke(null);
                args.Handled = true;
            }

            return;
        }

        if (_search.IsFocused || _reader.IsKeyboardFocusWithin)
        {
            return;
        }

        if (args.Key == Key.F5 || (args.KeyModifiers == KeyModifiers.Control && args.Key == Key.R))
        {
            RefreshRequested?.Invoke();
            args.Handled = true;
            return;
        }

        if (args.KeyModifiers == KeyModifiers.Control && args.Key == Key.Z)
        {
            if (_snapshot?.UndoLabel is not null)
            {
                UndoRequested?.Invoke();
            }

            args.Handled = true;
            return;
        }

        if (args.KeyModifiers == KeyModifiers.Shift && args.Key == Key.C)
        {
            if (_markAllButton.IsEnabled)
            {
                MarkAllReadRequested?.Invoke();
            }

            args.Handled = true;
            return;
        }

        if (args.Key is Key.J or Key.Down)
        {
            MoveSelection(1);
            args.Handled = true;
            return;
        }

        if (args.Key is Key.K or Key.Up)
        {
            MoveSelection(-1);
            args.Handled = true;
            return;
        }

        if (args.Key == Key.M && _appliedMessageId is { Length: > 0 } id)
        {
            var item = _messages.FirstOrDefault(message => string.Equals(message.Id, id, StringComparison.Ordinal));
            if (item is not null)
            {
                if (item.IsRead)
                {
                    RaiseForSelected(selectedIds => MarkUnreadRequested?.Invoke(selectedIds));
                }
                else
                {
                    RaiseForSelected(selectedIds => MarkReadRequested?.Invoke(selectedIds));
                }
            }

            args.Handled = true;
            return;
        }

        if (args.Key == Key.Delete && _appliedMessageId is { Length: > 0 } && _deleteButton.IsEnabled)
        {
            RaiseForSelected(deleteIds => DeleteRequested?.Invoke(deleteIds));
            args.Handled = true;
        }
    }

    private void MoveSelection(int delta)
    {
        if (_messages.Count == 0)
        {
            return;
        }

        var current = MessageIndex(_appliedMessageId);
        var next = Math.Clamp((current < 0 ? 0 : current + delta), 0, _messages.Count - 1);
        if (next != current)
        {
            _messageList.SelectedIndex = next;
            _messageList.ScrollIntoView(_messages[next]);
        }
    }

    private void RaiseForSelected(Action<IReadOnlyList<string>> raise)
    {
        var ids = SelectedMessageIds();
        if (ids.Count > 0)
        {
            raise(ids);
            return;
        }

        if (_appliedMessageId is { Length: > 0 } fallback)
        {
            raise([fallback]);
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
            Program.DisplayName,
            subtitle ?? string.Empty,
            CommandSet.Empty));
    }
}
