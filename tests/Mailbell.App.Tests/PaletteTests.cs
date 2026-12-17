// SPDX-FileCopyrightText: 2026 Younes BENMOUSSA <younes.benmoussa@bit-crafts.com>
// SPDX-License-Identifier: GPL-3.0-or-later

using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Styling;

namespace Mailbell.App.Tests;

public sealed class PaletteTests
{
    private static readonly Dictionary<string, string> LightTokens = new(StringComparer.Ordinal)
    {
        ["BackgroundBrush"] = "#F7F8F6",
        ["SurfaceBrush"] = "#FBFCFA",
        ["SurfaceRaisedBrush"] = "#ECF4F0",
        ["ForegroundBrush"] = "#14201C",
        ["MutedForegroundBrush"] = "#4A5A54",
        ["BorderBrush"] = "#D5DDD9",
        ["ViewBrush"] = "#FCFDFB",
        ["GridHeaderBrush"] = "#ECF4F0",
        ["RowNumberBrush"] = "#E7EEEA",
        ["GridLineBrush"] = "#D5DDD9",
        ["PrimaryBrush"] = "#047857",
        ["PrimaryForegroundBrush"] = "#ECFDF5",
        ["AccentTextBrush"] = "#065F46",
        ["HighlightBrush"] = "#ECF4F0",
        ["HoverBrush"] = "#E7EEEA",
        ["SelectedBrush"] = "#D1FAE5",
        ["ErrorBrush"] = "#B3261E",
        ["DestructiveBrush"] = "#B3261E",
        ["SuccessBrush"] = "#047857",
        ["WarningBrush"] = "#9A6A00",
        ["ScrimBrush"] = "#B314201C",
        ["ScrimForegroundBrush"] = "#ECFDF5",
    };

    private static readonly Dictionary<string, string> DarkTokens = new(StringComparer.Ordinal)
    {
        ["BackgroundBrush"] = "#0F1F1B",
        ["SurfaceBrush"] = "#142A23",
        ["SurfaceRaisedBrush"] = "#1B352C",
        ["ForegroundBrush"] = "#D9EDE5",
        ["MutedForegroundBrush"] = "#9DB8AD",
        ["BorderBrush"] = "#2D4A3F",
        ["ViewBrush"] = "#0C1A16",
        ["GridHeaderBrush"] = "#142A23",
        ["RowNumberBrush"] = "#11231E",
        ["GridLineBrush"] = "#2D4A3F",
        ["PrimaryBrush"] = "#10B981",
        ["PrimaryForegroundBrush"] = "#041F16",
        ["AccentTextBrush"] = "#6EE7B7",
        ["HighlightBrush"] = "#1B3A30",
        ["HoverBrush"] = "#173027",
        ["SelectedBrush"] = "#1F4539",
        ["ErrorBrush"] = "#F2A29B",
        ["DestructiveBrush"] = "#F2A29B",
        ["SuccessBrush"] = "#34D399",
        ["WarningBrush"] = "#F5C211",
        ["ScrimBrush"] = "#B3041F16",
        ["ScrimForegroundBrush"] = "#D9EDE5",
    };

    [Fact]
    public async Task The_light_theme_matches_the_verdant_signal_palette()
    {
        await HeadlessTestSession.RunAsync(() => AssertTokens(ThemeVariant.Light, LightTokens));
    }

    [Fact]
    public async Task The_dark_theme_matches_the_verdant_signal_palette()
    {
        await HeadlessTestSession.RunAsync(() => AssertTokens(ThemeVariant.Dark, DarkTokens));
    }

    [Fact]
    public async Task The_light_theme_does_not_keep_the_default_core_accent_or_paper()
    {
        await HeadlessTestSession.RunAsync(() =>
        {
            Assert.NotEqual(Color.Parse("#10B981"), Resolve(ThemeVariant.Light, "PrimaryBrush"));
            Assert.NotEqual(Color.Parse("#F4F6F5"), Resolve(ThemeVariant.Light, "BackgroundBrush"));
            Assert.NotEqual(Color.Parse("#1F2422"), Resolve(ThemeVariant.Light, "ForegroundBrush"));
        });
    }

    [Fact]
    public void The_product_icon_uses_the_verdant_signal_palette()
    {
        var icon = File.ReadAllText(FindRepositoryFile("packaging/icons/mailbell.svg")).ToLowerInvariant();

        Assert.Contains("#047857", icon, StringComparison.Ordinal);
        Assert.Contains("#f7f8f6", icon, StringComparison.Ordinal);
        Assert.Contains("#14201c", icon, StringComparison.Ordinal);
        Assert.Contains("#6ee7b7", icon, StringComparison.Ordinal);
        Assert.DoesNotContain("#10b981", icon, StringComparison.Ordinal);
    }

    private static void AssertTokens(ThemeVariant variant, IReadOnlyDictionary<string, string> expected)
    {
        foreach (var (key, hex) in expected)
        {
            Assert.Equal(Color.Parse(hex), Resolve(variant, key));
        }
    }

    private static Color Resolve(ThemeVariant variant, string key)
    {
        var application = Assert.IsAssignableFrom<Application>(Application.Current);
        Assert.True(application.TryFindResource(key, variant, out var value), key);
        var brush = Assert.IsType<SolidColorBrush>(value);
        return brush.Color;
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
