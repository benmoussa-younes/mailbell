// SPDX-FileCopyrightText: 2026 Younes BENMOUSSA <younes.benmoussa@bit-crafts.com>
// SPDX-License-Identifier: GPL-3.0-or-later

using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Styling;
using Core.UI.Hosting;
using Core.UI.Themes;

namespace Mailbell.App.Tests;

public sealed class PaletteTests
{
    [Fact]
    public async Task The_theme_is_provided_by_the_shared_core_resources()
    {
        await HeadlessTestSession.RunAsync(() =>
        {
            var application = Assert.IsAssignableFrom<CoreApplication>(Application.Current);
            Assert.Contains(application.Resources.MergedDictionaries, dictionary => dictionary is VerdantResources);
            var shared = new VerdantResources();
            foreach (var variant in new[] { ThemeVariant.Light, ThemeVariant.Dark })
            {
                Assert.True(shared.TryGetResource("PageBrush", variant, out var expected), "PageBrush");
                Assert.True(application.TryFindResource("PageBrush", variant, out var actual), "PageBrush");
                Assert.Equal(
                    Assert.IsType<SolidColorBrush>(expected).Color,
                    Assert.IsAssignableFrom<SolidColorBrush>(actual).Color);
            }
        });
    }

    [Fact]
    public async Task The_toolbar_glyphs_come_from_the_product_icons()
    {
        await HeadlessTestSession.RunAsync(() =>
        {
            var application = Assert.IsAssignableFrom<Application>(Application.Current);
            foreach (var key in new[]
            {
                "MailbellIconRefresh",
                "MailbellIconMarkRead",
                "MailbellIconMarkUnread",
                "MailbellIconDelete",
                "MailbellIconRestore",
                "MailbellIconMarkAllRead",
                "MailbellIconShowDeleted",
            })
            {
                Assert.True(application.TryFindResource(key, out var value), key);
                Assert.IsAssignableFrom<Geometry>(value);
            }
        });
    }

    [Fact]
    public void The_product_icon_uses_the_verdant_signal_palette_and_dark_tile()
    {
        var icon = File.ReadAllText(FindRepositoryFile("packaging/icons/mailbell.svg")).ToLowerInvariant();

        Assert.Contains("fill=\"#041f16\"", icon, StringComparison.Ordinal);
        Assert.Contains("#047857", icon, StringComparison.Ordinal);
        Assert.Contains("#ffffff", icon, StringComparison.Ordinal);
        Assert.Contains("#a7f3d0", icon, StringComparison.Ordinal);
        Assert.DoesNotContain("#10b981", icon, StringComparison.Ordinal);
    }

    [Fact]
    public void The_desktop_entry_launches_the_graphics_entry_point()
    {
        var desktop = File.ReadAllText(FindRepositoryFile("packaging/mailbell.desktop"));

        Assert.Contains("Exec=mailbell --graphics", desktop, StringComparison.Ordinal);
    }

    private static string FindRepositoryFile(string relative)
    {
        var directory = AppContext.BaseDirectory;
        while (!string.IsNullOrEmpty(directory))
        {
            var candidate = Path.Combine(directory, relative);
            if (File.Exists(candidate))
            {
                return candidate;
            }

            directory = Path.GetDirectoryName(directory);
        }

        throw new FileNotFoundException(relative);
    }
}
