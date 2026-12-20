// SPDX-FileCopyrightText: 2026 Younes BENMOUSSA <younes.benmoussa@bit-crafts.com>
// SPDX-License-Identifier: GPL-3.0-or-later

using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Mailbell.App.Views;
using Mailbell.Core.Presentation;

namespace Mailbell.App.Tests;

public sealed class ViewPerformanceTests
{
    [Fact]
    public async Task A_large_message_list_virtualizes_rows_and_replaces_the_source_only_on_change()
    {
        await HeadlessTestSession.RunAsync(() =>
        {
            var view = new MailbellView();
            var window = new Window { Content = view, Width = 1_180, Height = 760 };
            try
            {
                window.Show();
                var messages = Enumerable.Range(0, 5_000)
                    .Select(index => new MailMessageItem(
                        string.Create(System.Globalization.CultureInfo.InvariantCulture, $"id-{index}"),
                        "System mail",
                        "root@example.test",
                        string.Create(System.Globalization.CultureInfo.InvariantCulture, $"subject-{index}"),
                        "preview",
                        "2026-01-01 10:00",
                        index % 2 == 0))
                    .ToArray();
                var snapshot = Snapshot(messages);
                view.ShowSnapshot(snapshot);
                Dispatcher.UIThread.RunJobs();
                var source = view.MessageList.ItemsSource;

                view.ShowSnapshot(snapshot);
                Assert.Same(source, view.MessageList.ItemsSource);
                var changed = messages.ToArray();
                changed[0] = changed[0] with { IsRead = !changed[0].IsRead };
                view.ShowSnapshot(Snapshot(changed));
                Assert.NotSame(source, view.MessageList.ItemsSource);
                Dispatcher.UIThread.RunJobs();

                Assert.Equal(5_000, view.MessageItems.Count);
                Assert.NotNull(view.MessageList.ItemsSource);
                var realizedRows = view.MessageList.GetVisualDescendants().OfType<MessageRowView>().ToArray();
                Assert.InRange(realizedRows.Length, 1, 100);
                Assert.Contains("subject-", AutomationProperties.GetName(realizedRows[0]), StringComparison.Ordinal);
                string? selectedId = null;
                view.MessageSelected += id => selectedId = id;
                view.MessageList.SelectedIndex = 0;
                Assert.Equal("id-0", selectedId);
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Fact]
    public async Task A_long_message_body_virtualizes_chunks_and_scrolls()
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
                    Enumerable.Range(1, 20_000).Select(index =>
                        string.Create(
                            System.Globalization.CultureInfo.InvariantCulture,
                            $"line {index} {new string('x', 60)}")));
                view.ShowSnapshot(Snapshot(
                    [
                        new MailMessageItem(
                            "long",
                            "System mail",
                            "root@example.test",
                            "Long report",
                            "preview",
                            "2026-01-01 10:00",
                            false),
                    ],
                    reader: new MailReaderModel(
                        "long",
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
    public async Task A_long_single_line_body_keeps_every_chunk_bounded_and_virtualized()
    {
        await HeadlessTestSession.RunAsync(() =>
        {
            var view = new MailbellView();
            var window = new Window { Content = view, Width = 1_200, Height = 760 };
            try
            {
                window.Show();
                var body = new string('x', 400_000);
                view.ShowSnapshot(Snapshot(
                    [
                        new MailMessageItem(
                            "long-line",
                            "System mail",
                            "root@example.test",
                            "Long line",
                            "preview",
                            "2026-01-01 10:00",
                            false),
                    ],
                    reader: new MailReaderModel(
                        "long-line",
                        "Long line",
                        "root@example.test",
                        "younes@example.test",
                        "2026-01-01 10:00",
                        body,
                        [],
                        false)));
                Dispatcher.UIThread.RunJobs();

                Assert.Equal(body, view.Reader.BodyText);
                Assert.True(view.Reader.BodyChunkCount >= 25);
                Assert.InRange(view.Reader.MaxBodyChunkLength, 1, 16 * 1024);
                Assert.InRange(view.Reader.RealizedBodyChunkCount, 1, 20);
                var scroll = view.Reader.BodyScrollViewer;
                Assert.True(scroll.Extent.Height > scroll.Viewport.Height);
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Fact]
    public async Task The_source_selector_lists_sources_and_raises_the_selection()
    {
        await HeadlessTestSession.RunAsync(() =>
        {
            var view = new MailbellView();
            string? selected = "unset";
            view.SourceSelected += path => selected = path;
            var snapshot = new MailboxViewSnapshot(
                [
                    new MailSourceItem(null, "All mail", "2 messages", 2, 2, true, false, null),
                    new MailSourceItem("/var/mail/test", "System mail", "1 message", 1, 1, false, true, "The source is unreadable."),
                    new MailSourceItem("/home/test/.maildir", "Maildir", "1 message", 1, 1, false, false, null),
                ],
                [new MailMessageItem("id", "System mail", "root@example.test", "s", "p", "2026-01-01 10:00", false)],
                null,
                null,
                string.Empty,
                1,
                1,
                "Last scan 12:00:00",
                null,
                null);
            view.ShowSnapshot(snapshot);

            view.SourceSelector.SelectedIndex = 1;

            Assert.Equal("/var/mail/test", selected);
            var sources = view.SourceSelector.ItemsSource!.Cast<MailSourceItem>().ToArray();
            Assert.Equal(3, sources.Length);
            Assert.Contains(sources, static source => source.Name == "Maildir" && source.Path == "/home/test/.maildir");
            Assert.Contains(sources, static source => source.HasError && source.Error == "The source is unreadable.");

            view.ShowSnapshot(snapshot with { SelectedSourcePath = "/var/mail/test" });

            var selectedItem = Assert.IsType<MailSourceItem>(view.SourceSelector.SelectedItem);
            Assert.Equal("/var/mail/test", selectedItem.Path);
        });
    }

    [Fact]
    public async Task The_reader_clears_its_text_when_no_message_is_shown()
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
                "secret body",
                ["report.txt"],
                false));

            reader.Show(null);

            Assert.False(reader.HasReader);
            Assert.Equal(string.Empty, reader.BodyText);
            Assert.Equal(string.Empty, reader.SubjectText);
            Assert.False(reader.AttachmentsVisible);
            Assert.Equal(string.Empty, reader.AttachmentsText);
        });
    }

    private static MailboxViewSnapshot Snapshot(
        IReadOnlyList<MailMessageItem> messages,
        MailReaderModel? reader = null) =>
        new(
            [
                new MailSourceItem(null, "All mail", "2 messages", 2, 2, true, false, null),
                new MailSourceItem("/var/mail/test", "System mail", "2 messages", 2, 2, false, false, null),
            ],
            messages,
            null,
            null,
            string.Empty,
            2,
            2,
            "Last scan 12:00:00",
            null,
            reader);
}
