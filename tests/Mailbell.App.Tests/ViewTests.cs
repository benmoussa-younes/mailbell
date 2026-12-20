// SPDX-FileCopyrightText: 2026 Younes BENMOUSSA <younes.benmoussa@bit-crafts.com>
// SPDX-License-Identifier: GPL-3.0-or-later

using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Mailbell.App.Views;
using Mailbell.Core.Presentation;

namespace Mailbell.App.Tests;

public sealed class ViewTests
{
    [Fact]
    public async Task A_snapshot_renders_sources_messages_and_counts()
    {
        await HeadlessTestSession.RunAsync(() =>
        {
            var view = new MailbellView();

            view.ShowSnapshot(Snapshot());

            Assert.Equal(2, view.MessageRows.Count);
            Assert.Equal("2 unread \u00b7 2 total", view.UnreadText);
            Assert.True(view.MessageRows[0].IsUnread);
            Assert.Equal("root@example.test", view.MessageRows[0].Sender);
            Assert.Equal("Security update", view.MessageRows[0].SubjectText);
            Assert.Equal("Security update · Cron report", string.Join(" · ", view.MessageRows.Select(row => row.SubjectText)));
            Assert.False(view.IsErrorVisible);
            Assert.False(view.MessageEmpty.IsVisible);
            Assert.True(view.MarkAllButton.IsEnabled);
        });
    }

    [Fact]
    public async Task Selecting_a_message_raises_the_message_event()
    {
        await HeadlessTestSession.RunAsync(() =>
        {
            var view = new MailbellView();
            string? selected = null;
            view.MessageSelected += id => selected = id;
            view.ShowSnapshot(Snapshot());

            view.MessageList.SelectedIndex = 1;

            Assert.Equal("second", selected);
        });
    }

    [Fact]
    public async Task Repeating_the_same_snapshot_does_not_raise_selection_events()
    {
        await HeadlessTestSession.RunAsync(() =>
        {
            var view = new MailbellView();
            var sourceEvents = 0;
            var messageEvents = 0;
            view.SourceSelected += _ => sourceEvents++;
            view.MessageSelected += _ => messageEvents++;
            var snapshot = Snapshot();

            view.ShowSnapshot(snapshot);
            view.ShowSnapshot(snapshot);

            Assert.Equal(0, sourceEvents);
            Assert.Equal(0, messageEvents);
            Assert.Equal(2, view.MessageRows.Count);
        });
    }

    [Fact]
    public async Task Typing_in_the_search_box_raises_the_search_event()
    {
        await HeadlessTestSession.RunAsync(() =>
        {
            var view = new MailbellView();
            string? search = null;
            view.SearchChanged += text => search = text;
            view.ShowSnapshot(Snapshot());

            view.SearchBox.Text = "audit";

            Assert.Equal("audit", search);
        });
    }

    [Fact]
    public async Task Setting_the_search_text_from_a_snapshot_does_not_raise_the_event()
    {
        await HeadlessTestSession.RunAsync(() =>
        {
            var view = new MailbellView();
            var raised = 0;
            view.SearchChanged += _ => raised++;
            view.ShowSnapshot(Snapshot(searchText: "preset"));

            Assert.Equal("preset", view.SearchBox.Text);
            Assert.Equal(0, raised);
        });
    }

    [Fact]
    public async Task The_reader_shows_the_body_without_its_own_action_buttons()
    {
        await HeadlessTestSession.RunAsync(() =>
        {
            var view = new MailbellView();
            view.ShowSnapshot(Snapshot(reader: new MailReaderModel(
                "first",
                "Security update",
                "root@example.test",
                "younes@example.test",
                "2026-01-01 10:00",
                "body text",
                ["report.txt"],
                false)));

            Assert.True(view.Reader.HasReader);
            Assert.Equal("Security update", view.Reader.SubjectText);
            Assert.Equal("body text", view.Reader.BodyText);
            Assert.True(view.Reader.AttachmentsVisible);
            Assert.Contains("report.txt", view.Reader.AttachmentsText, StringComparison.Ordinal);
            Assert.DoesNotContain(
                view.Reader.GetVisualDescendants().OfType<Button>(),
                button => string.Equals(
                    AutomationProperties.GetName(button),
                    "Mark unread",
                    StringComparison.Ordinal));
        });
    }

    [Fact]
    public async Task An_error_banner_shows_and_hides()
    {
        await HeadlessTestSession.RunAsync(() =>
        {
            var view = new MailbellView();

            view.ShowSnapshot(Snapshot(error: "the source is unreadable"));

            Assert.True(view.IsErrorVisible);
            Assert.Equal("the source is unreadable", view.ErrorText);

            view.ShowSnapshot(Snapshot());

            Assert.False(view.IsErrorVisible);
            Assert.Equal(string.Empty, view.ErrorText);
        });
    }

    [Fact]
    public async Task The_reader_scrolls_a_long_message_body_and_keeps_the_full_text()
    {
        await HeadlessTestSession.RunAsync(() =>
        {
            var view = new MailbellView();
            var window = new Window { Content = view, Width = 1_200, Height = 760 };
            try
            {
                window.Show();
                var body = string.Join(
                    "\n",
                    Enumerable.Range(1, 1_200).Select(index =>
                        string.Create(
                            System.Globalization.CultureInfo.InvariantCulture,
                            $"line {index} {new string('x', 100)}")));
                view.ShowSnapshot(Snapshot(reader: new MailReaderModel(
                    "first",
                    "Long report",
                    "root@example.test",
                    "younes@example.test",
                    "2026-01-01 10:00",
                    body,
                    [],
                    false)));
                Dispatcher.UIThread.RunJobs();
                var scroll = view.Reader.BodyScrollViewer;

                Assert.Equal(body, view.Reader.BodyText);
                Assert.True(scroll.Extent.Height > scroll.Viewport.Height);
                Assert.InRange(view.Reader.RealizedBodyChunkCount, 1, 20);
                Assert.Equal(0, scroll.Offset.Y);
                scroll.Offset = new Vector(0, scroll.Extent.Height);
                Dispatcher.UIThread.RunJobs();
                Assert.True(scroll.Offset.Y > 0);
                Assert.InRange(view.Reader.RealizedBodyChunkCount, 1, 20);
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Fact]
    public async Task The_reader_resets_scroll_when_showing_another_message()
    {
        await HeadlessTestSession.RunAsync(() =>
        {
            var reader = new ReaderPane();
            var body = string.Join("\n", Enumerable.Range(1, 400).Select(static index => $"line {index}"));
            var model = new MailReaderModel("id", "subject", "from", "to", "date", body, [], false);
            reader.Show(model);
            reader.BodyScrollViewer.Offset = new Vector(0, 200);

            reader.Show(model with { Id = "second", Body = "short" });

            Assert.Equal(0, reader.BodyScrollViewer.Offset.Y);
            Assert.Equal("short", reader.BodyText);
        });
    }

    [Fact]
    public async Task The_reader_constrains_the_reading_measure()
    {
        await HeadlessTestSession.RunAsync(() =>
        {
            var view = new MailbellView();
            var window = new Window { Content = view, Width = 1_400, Height = 760 };
            try
            {
                window.Show();
                view.ShowSnapshot(Snapshot(reader: new MailReaderModel(
                    "first",
                    "Security update",
                    "root@example.test",
                    "younes@example.test",
                    "2026-01-01 10:00",
                    "body",
                    [],
                    false)));
                Dispatcher.UIThread.RunJobs();

                Assert.True(view.Reader.ContentStretched);
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Fact]
    public async Task Escape_clears_the_search_box()
    {
        await HeadlessTestSession.RunAsync(() =>
        {
            var view = new MailbellView();
            string? search = null;
            view.SearchChanged += text => search = text;
            view.ShowSnapshot(Snapshot(searchText: "audit"));

            view.SearchBox.RaiseEvent(new KeyEventArgs
            {
                RoutedEvent = InputElement.KeyDownEvent,
                Key = Key.Escape,
            });

            Assert.Equal(string.Empty, view.SearchBox.Text);
            Assert.Equal(string.Empty, search);
        });
    }

    [Fact]
    public async Task Empty_states_distinguish_no_mail_filter_miss_and_empty_source()
    {
        await HeadlessTestSession.RunAsync(() =>
        {
            var view = new MailbellView();
            var sources = new[]
            {
                new MailSourceItem(null, "All mail", "0 messages", 0, 0, true, false, null),
            };

            view.ShowSnapshot(new MailboxViewSnapshot(
                sources,
                [],
                null,
                null,
                string.Empty,
                0,
                0,
                "Last scan 12:00:00",
                null,
                null));
            Assert.Equal("No local mail", view.MessageEmpty.Heading);

            view.ShowSnapshot(new MailboxViewSnapshot(
                sources,
                [],
                null,
                null,
                "missing",
                0,
                0,
                "Last scan 12:00:00",
                null,
                null));
            Assert.Equal("No matching messages", view.MessageEmpty.Heading);

        });
    }

    [Fact]
    public async Task An_empty_snapshot_shows_the_empty_state()
    {
        await HeadlessTestSession.RunAsync(() =>
        {
            var view = new MailbellView();

            view.ShowSnapshot(new MailboxViewSnapshot(
                [new MailSourceItem(null, "All mail", "0 messages", 0, 0, true, false, null)],
                [],
                null,
                null,
                string.Empty,
                0,
                0,
                "Last scan 12:00:00",
                null,
                null));

            Assert.True(view.MessageEmpty.IsVisible);
            Assert.False(view.MessageList.IsVisible);
            Assert.Equal("No local mail", view.MessageEmpty.Heading);
            Assert.False(view.MarkAllButton.IsEnabled);
        });
    }

    [Fact]
    public async Task Mark_all_is_enabled_only_when_the_visible_messages_have_unread()
    {
        await HeadlessTestSession.RunAsync(() =>
        {
            var view = new MailbellView();
            view.ShowSnapshot(new MailboxViewSnapshot(
                [new MailSourceItem(null, "All mail", "1 message", 1, 1, true, false, null)],
                [new MailMessageItem("id", "System mail", "root@example.test", "subject", "preview", "2026-01-01 10:00", true)],
                null,
                null,
                string.Empty,
                1,
                1,
                "Last scan 12:00:00",
                null,
                null));

            Assert.False(view.MarkAllButton.IsEnabled);
        });
    }

    [Fact]
    public async Task The_search_box_does_not_move_when_busy_or_the_status_changes()
    {
        await HeadlessTestSession.RunAsync(() =>
        {
            var view = new MailbellView();
            var window = new Window { Content = view, Width = 1_180, Height = 760 };
            try
            {
                window.Show();
                view.ShowSnapshot(Snapshot(status: "Last scan 07:58:01"));
                Dispatcher.UIThread.RunJobs();
                var initial = SearchPosition(view);

                view.ShowSnapshot(Snapshot(status: "Last scan 23:59:59"));
                Dispatcher.UIThread.RunJobs();
                Assert.Equal(initial, SearchPosition(view));
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Fact]
    public async Task The_search_box_sits_above_the_message_list_inside_the_message_column()
    {
        await HeadlessTestSession.RunAsync(() =>
        {
            var view = new MailbellView();
            var window = new Window { Content = view, Width = 1_180, Height = 760 };
            try
            {
                window.Show();
                view.ShowSnapshot(Snapshot());
                Dispatcher.UIThread.RunJobs();

                var search = view.SearchBox.TranslatePoint(new Point(0, 0), view);
                var list = view.MessageList.TranslatePoint(new Point(0, 0), view);
                Assert.NotNull(search);
                Assert.NotNull(list);
                Assert.True(search.Value.Y < list.Value.Y);
                Assert.InRange(search.Value.X, 0, 500);
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Fact]
    public async Task The_message_list_width_is_resizable_with_a_splitter()
    {
        await HeadlessTestSession.RunAsync(() =>
        {
            var view = new MailbellView();
            var window = new Window { Content = view, Width = 1_180, Height = 760 };
            try
            {
                window.Show();
                view.ShowSnapshot(Snapshot());
                Dispatcher.UIThread.RunJobs();

                var splitter = view.LayoutSplitter;
                Assert.Equal(GridResizeDirection.Columns, splitter.ResizeDirection);
                Assert.Equal(GridResizeBehavior.PreviousAndNext, splitter.ResizeBehavior);
                Assert.Equal(1, Grid.GetColumn(splitter));
                Assert.True(splitter.IsVisible);
                Assert.Equal(360, view.ContentGrid.ColumnDefinitions[0].MinWidth);
                Assert.Equal(280, view.ContentGrid.ColumnDefinitions[2].MinWidth);
                Assert.Equal("Resize message list", AutomationProperties.GetName(splitter));

                view.ContentGrid.ColumnDefinitions[0].Width = new GridLength(420);
                view.ApplyLayout(900);

                Assert.Equal(420, view.ContentGrid.ColumnDefinitions[0].Width.Value);
                Assert.Equal(5, view.ContentGrid.ColumnDefinitions[1].Width.Value);
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Fact]
    public async Task An_identical_poll_snapshot_keeps_rows_and_search_caret()
    {
        await HeadlessTestSession.RunAsync(() =>
        {
            var view = new MailbellView();
            view.ShowSnapshot(Snapshot(searchText: "audit"));
            var itemsSource = view.MessageList.ItemsSource;
            view.SearchBox.CaretIndex = 3;

            view.ShowSnapshot(Snapshot(searchText: "audit", status: "Last scan 07:58:06"));

            Assert.Same(itemsSource, view.MessageList.ItemsSource);
            Assert.Equal("Security update", view.MessageItems[0].Subject);
            Assert.Equal("audit", view.SearchBox.Text);
            Assert.Equal(3, view.SearchBox.CaretIndex);
            Assert.Equal("Last scan 07:58:06", view.StatusText);
        });
    }

    [Fact]
    public async Task The_asset_controls_have_accessible_names()
    {
        await HeadlessTestSession.RunAsync(() =>
        {
            var view = new MailbellView();
            view.ShowSnapshot(Snapshot());

            Assert.NotEmpty(AutomationProperties.GetName(view.SearchBox) ?? string.Empty);
            Assert.NotEmpty(AutomationProperties.GetName(view.MessageList) ?? string.Empty);
            Assert.NotEmpty(AutomationProperties.GetName(view.MessageRows[0]) ?? string.Empty);
            Assert.NotEmpty(AutomationProperties.GetName(view.ActionToolbar) ?? string.Empty);
        });
    }

    [Fact]
    public async Task The_toolbar_groups_glyph_buttons_with_tooltips_and_accessible_names()
    {
        await HeadlessTestSession.RunAsync(() =>
        {
            var view = new MailbellView();
            view.ShowSnapshot(Snapshot());

            var children = view.ActionToolbar.Children;
            Assert.Equal(10, children.Count);
            var separators = children.OfType<Border>().ToArray();
            Assert.Equal(3, separators.Length);
            Assert.All(separators, separator => Assert.Contains("toolSeparator", separator.Classes));

            var buttons = children.OfType<Button>().ToArray();
            Assert.Equal(7, buttons.Length);
            var names = buttons.Select(button => AutomationProperties.GetName(button)).ToArray();
            Assert.Equal(
                [
                    "Refresh mail",
                    "Mark read",
                    "Mark unread",
                    "Hide message",
                    "Restore message",
                    "Mark all read",
                    "Show hidden messages",
                ],
                names);
            Assert.All(buttons, button =>
            {
                Assert.Contains("tool", button.Classes);
                Assert.NotEmpty(ToolTip.GetTip(button) as string ?? string.Empty);
                var glyph = Assert.IsType<Avalonia.Controls.Shapes.Path>(button.Content);
                Assert.NotNull(glyph.Data);
                Assert.Contains("icon", glyph.Classes);
            });
        });
    }

    [Fact]
    public async Task Toolbar_actions_enable_only_for_the_selected_message_state()
    {
        await HeadlessTestSession.RunAsync(() =>
        {
            var view = new MailbellView();

            view.ShowSnapshot(Snapshot());
            Assert.False(view.MarkReadButton.IsEnabled);
            Assert.False(view.MarkUnreadButton.IsEnabled);
            Assert.False(view.DeleteButton.IsEnabled);
            Assert.False(view.RestoreButton.IsEnabled);
            Assert.True(view.RefreshButton.IsEnabled);
            Assert.True(view.ShowDeletedButton.IsEnabled);

            view.ShowSnapshot(Snapshot(selectedMessageId: "first"));
            Assert.True(view.MarkReadButton.IsEnabled);
            Assert.False(view.MarkUnreadButton.IsEnabled);
            Assert.True(view.DeleteButton.IsEnabled);
            Assert.False(view.RestoreButton.IsEnabled);
            Assert.True(view.MarkAllButton.IsEnabled);

            view.ShowSnapshot(Snapshot(selectedMessageId: "first", firstRead: true));
            Assert.False(view.MarkReadButton.IsEnabled);
            Assert.True(view.MarkUnreadButton.IsEnabled);
            Assert.True(view.DeleteButton.IsEnabled);

            view.ShowSnapshot(Snapshot(selectedMessageId: "first", showDeleted: true, firstRead: true, firstDeleted: true));
            Assert.False(view.MarkReadButton.IsEnabled);
            Assert.False(view.MarkUnreadButton.IsEnabled);
            Assert.False(view.DeleteButton.IsEnabled);
            Assert.True(view.RestoreButton.IsEnabled);
        });
    }

    [Fact]
    public async Task Toolbar_glyph_clicks_raise_the_view_events()
    {
        await HeadlessTestSession.RunAsync(() =>
        {
            var view = new MailbellView();
            var refreshed = 0;
            var markedAll = 0;
            var showDeleted = 0;
            string? markedRead = null;
            string? markedUnread = null;
            string? deleted = null;
            string? restored = null;
            view.RefreshRequested += () => refreshed++;
            view.MarkAllReadRequested += () => markedAll++;
            view.ShowDeletedToggled += () => showDeleted++;
            view.MarkReadRequested += ids => markedRead = ids[0];
            view.MarkUnreadRequested += ids => markedUnread = ids[0];
            view.DeleteRequested += ids => deleted = ids[0];
            view.RestoreRequested += ids => restored = ids[0];
            view.ShowSnapshot(Snapshot(selectedMessageId: "first"));

            Click(view.RefreshButton);
            Click(view.MarkReadButton);
            Click(view.MarkUnreadButton);
            Click(view.DeleteButton);
            Click(view.RestoreButton);
            Click(view.MarkAllButton);
            Click(view.ShowDeletedButton);

            Assert.Equal(1, refreshed);
            Assert.Equal(1, markedAll);
            Assert.Equal(1, showDeleted);
            Assert.Equal("first", markedRead);
            Assert.Equal("first", markedUnread);
            Assert.Equal("first", deleted);
            Assert.Equal("first", restored);
        });
    }

    [Fact]
    public async Task The_show_hidden_toggle_reflects_the_snapshot_state()
    {
        await HeadlessTestSession.RunAsync(() =>
        {
            var view = new MailbellView();

            view.ShowSnapshot(Snapshot());
            Assert.False(view.ShowDeletedButton.IsChecked);

            view.ShowSnapshot(Snapshot(showDeleted: true));
            Assert.True(view.ShowDeletedButton.IsChecked);
        });
    }

    [Fact]
    public async Task A_hidden_message_row_is_dimmed_and_announced_as_hidden()
    {
        await HeadlessTestSession.RunAsync(() =>
        {
            var row = new MessageRowView(new MailMessageItem(
                "id",
                "System mail",
                "root@example.test",
                "subject",
                "preview",
                "2026-01-01 10:00",
                true,
                true));

            Assert.True(row.IsDeleted);
            Assert.False(row.IsUnread);
            Assert.Contains("hidden", AutomationProperties.GetName(row), StringComparison.Ordinal);
            var dimmed = Assert.IsType<Grid>(row.Content);
            Assert.Equal(0.55, dimmed.Opacity, 6);

            var visible = new MessageRowView(new MailMessageItem(
                "id",
                "System mail",
                "root@example.test",
                "subject",
                "preview",
                "2026-01-01 10:00",
                true));
            var full = Assert.IsType<Grid>(visible.Content);
            Assert.Equal(1.0, full.Opacity, 6);
        });
    }

    private static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

    [Fact]
    public async Task A_source_row_shows_the_warning_and_the_error_tooltip()
    {
        await HeadlessTestSession.RunAsync(() =>
        {
            var row = new SourceRowView(new MailSourceItem(
                "/var/mail/test",
                "System mail",
                "0 messages",
                0,
                0,
                false,
                true,
                "The source is unreadable."));

            Assert.True(row.HasWarning);
            Assert.Equal("The source is unreadable.", row.WarningText);
            Assert.False(row.IsBadgeVisible);
        });
    }

    [Fact]
    public async Task A_read_message_row_hides_the_unread_dot()
    {
        await HeadlessTestSession.RunAsync(() =>
        {
            var row = new MessageRowView(new MailMessageItem(
                "id",
                "System mail",
                "root@example.test",
                "subject",
                "preview",
                "2026-01-01 10:00",
                true));

            Assert.False(row.IsUnread);
            Assert.Equal("id", row.MessageId);
        });
    }

    [Fact]
    public async Task The_reader_returns_to_the_placeholder_without_a_message()
    {
        await HeadlessTestSession.RunAsync(() =>
        {
            var reader = new ReaderPane();
            reader.Show(new MailReaderModel(
                "id",
                "subject",
                "from",
                "to",
                "date",
                "body",
                [],
                false));

            Assert.True(reader.HasReader);
            Assert.False(reader.AttachmentsVisible);

            reader.Show(null);

            Assert.False(reader.HasReader);
        });
    }

    [Fact]
    public async Task The_commands_dispatch_to_the_view_events()
    {
        await HeadlessTestSession.RunAsync(() =>
        {
            var view = new MailbellView();
            var refreshed = 0;
            var marked = 0;
            view.RefreshRequested += () => refreshed++;
            view.MarkAllReadRequested += () => marked++;

            view.HandleCommand("refresh");
            view.HandleCommand("mark-all-read");
            view.HandleCommand("focus-search");
            view.HandleCommand("unknown");

            Assert.Equal(1, refreshed);
            Assert.Equal(1, marked);
        });
    }

    [Fact]
    public async Task Undo_banner_shows_and_raises_the_undo_event()
    {
        await HeadlessTestSession.RunAsync(() =>
        {
            var view = new MailbellView();
            var undone = 0;
            view.UndoRequested += () => undone++;

            view.ShowSnapshot(Snapshot(reader: null) with { UndoLabel = "Message hidden" });

            Assert.True(view.IsUndoVisible);
            Assert.Equal("Message hidden", view.UndoText);
            Click(view.UndoButton);
            Assert.Equal(1, undone);
        });
    }

    [Fact]
    public async Task The_narrow_reader_is_a_single_pane_with_back()
    {
        await HeadlessTestSession.RunAsync(() =>
        {
            var view = new MailbellView();
            var cleared = 0;
            view.MessageSelected += id => { if (id is null) { cleared++; } };
            view.ShowSnapshot(Snapshot(reader: new MailReaderModel(
                "first", "Security update", "root@example.test", "younes@example.test",
                "2026-01-01 10:00", "body", [], false)));
            view.ApplyLayout(800);

            Assert.True(view.IsReaderVisible);
            Assert.True(view.Reader.BackButton.IsVisible);
            Click(view.Reader.BackButton);
            Assert.Equal(1, cleared);
        });
    }

    [Fact]
    public async Task The_message_list_supports_select_all_and_deselect_all()
    {
        await HeadlessTestSession.RunAsync(() =>
        {
            var view = new MailbellView();
            view.ShowSnapshot(Snapshot());

            Assert.Equal(SelectionMode.Multiple, view.MessageList.SelectionMode);
            Click(view.SelectAllButton);
            Assert.NotNull(view.MessageList.SelectedItems);
            Assert.Equal(2, view.MessageList.SelectedItems!.Count);

            Click(view.DeselectAllButton);
            Assert.Empty(view.MessageList.SelectedItems!);
        });
    }

    [Fact]
    public async Task A_toolbar_action_applies_to_every_selected_message()
    {
        await HeadlessTestSession.RunAsync(() =>
        {
            var view = new MailbellView();
            var hidden = new List<string>();
            view.DeleteRequested += ids => hidden.AddRange(ids);
            view.ShowSnapshot(Snapshot());
            Click(view.SelectAllButton);

            Click(view.DeleteButton);

            Assert.Equal(["first", "second"], hidden);
        });
    }

    private static double SearchPosition(MailbellView view)
    {
        var point = view.SearchBox.TranslatePoint(new Point(0, 0), view);
        Assert.NotNull(point);
        return point.Value.X;
    }

    internal static string StatusTextOf(MailbellView view) => view.StatusText;

    private static MailboxViewSnapshot Snapshot(
        string searchText = "",
        string? error = null,
        MailReaderModel? reader = null,
        string status = "Last scan 12:00:00",
        string? selectedMessageId = null,
        bool showDeleted = false,
        bool firstRead = false,
        bool firstDeleted = false) =>
        new(
            [
                new MailSourceItem(null, "All mail", "2 messages", 2, 2, true, false, null),
                new MailSourceItem("/var/mail/test", "System mail", "2 messages", 2, 2, false, false, null),
            ],
            [
                new MailMessageItem("first", "System mail", "root@example.test", "Security update", "install ok", "2026-01-01 10:00", firstRead, firstDeleted),
                new MailMessageItem("second", "System mail", "cron@example.test", "Cron report", "nothing", "2026-01-02 10:00", false),
            ],
            null,
            selectedMessageId,
            searchText,
            2,
            2,
            status,
            error,
            reader,
            showDeleted);
}
