// SPDX-FileCopyrightText: 2026 Younes BENMOUSSA <younes.benmoussa@bit-crafts.com>
// SPDX-License-Identifier: GPL-3.0-or-later

using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;
using Mailbell.App.Views;
using Mailbell.Core.Presentation;

namespace Mailbell.App.Tests;

public sealed class ViewThemeTests
{
    [Fact]
    public async Task Dynamic_view_brushes_follow_the_active_verdant_theme()
    {
        await HeadlessTestSession.RunAsync(() =>
        {
            var application = Assert.IsAssignableFrom<Application>(Application.Current);
            var previous = application.RequestedThemeVariant;
            try
            {
                application.RequestedThemeVariant = ThemeVariant.Dark;
                var view = new MailbellView();
                var row = new MessageRowView(new MailMessageItem(
                    "id",
                    "System mail",
                    "root@example.test",
                    "subject",
                    "preview",
                    "2026-01-01 10:00",
                    false));
                var source = new SourceRowView(new MailSourceItem(
                    "/var/mail/test",
                    "System mail",
                    "1 message",
                    1,
                    1,
                    false,
                    true,
                    "error"));
                var panel = new StackPanel();
                panel.Children.Add(view);
                panel.Children.Add(row);
                panel.Children.Add(source);
                var window = new Window { Content = panel };
                try
                {
                    window.Show();
                    view.ShowSnapshot(Snapshot(error: "boom"));
                    Dispatcher.UIThread.RunJobs();

                    var darkError = Assert.IsType<SolidColorBrush>(view.ErrorBanner.Background);
                    Assert.Equal(ResolveColor(application, "SurfaceRaisedBrush", ThemeVariant.Dark), darkError.Color);
                    Assert.NotEqual(ResolveColor(application, "SurfaceRaisedBrush", ThemeVariant.Light), darkError.Color);

                    var darkDot = Assert.IsType<SolidColorBrush>(row.UnreadDot.Fill);
                    Assert.Equal(ResolveColor(application, "PrimaryBrush", ThemeVariant.Dark), darkDot.Color);

                    var darkBadge = Assert.IsType<SolidColorBrush>(source.Badge.Background);
                    Assert.Equal(ResolveColor(application, "PrimaryBrush", ThemeVariant.Dark), darkBadge.Color);
                    var darkWarning = Assert.IsType<SolidColorBrush>(source.WarningIndicator.Foreground);
                    Assert.Equal(ResolveColor(application, "WarningBrush", ThemeVariant.Dark), darkWarning.Color);

                    application.RequestedThemeVariant = ThemeVariant.Light;
                    Dispatcher.UIThread.RunJobs();

                    var lightError = Assert.IsType<SolidColorBrush>(view.ErrorBanner.Background);
                    Assert.Equal(ResolveColor(application, "SurfaceRaisedBrush", ThemeVariant.Light), lightError.Color);
                    Assert.NotEqual(darkError.Color, lightError.Color);
                }
                finally
                {
                    window.Close();
                }
            }
            finally
            {
                application.RequestedThemeVariant = previous;
            }
        });
    }

    private static Color ResolveColor(Application application, string key, ThemeVariant variant)
    {
        Assert.True(application.TryFindResource(key, variant, out var value), key);
        return Assert.IsType<SolidColorBrush>(value).Color;
    }

    private static MailboxViewSnapshot Snapshot(string? error = null) =>
        new(
            [new MailSourceItem(null, "All mail", "0 messages", 0, 0, true, false, null)],
            [],
            null,
            null,
            string.Empty,
            0,
            0,
            "Last scan 12:00:00",
            error,
            null);
}
