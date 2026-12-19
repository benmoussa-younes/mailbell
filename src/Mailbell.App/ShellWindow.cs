// SPDX-FileCopyrightText: 2026 Younes BENMOUSSA <younes.benmoussa@bit-crafts.com>
// SPDX-License-Identifier: GPL-3.0-or-later

using Avalonia;
using Avalonia.Controls;
using Avalonia.Platform;
using Avalonia.Controls.ApplicationLifetimes;
using Core.Diagnostics;
using Core.Mvp.Presentation;
using Core.Mvp.Services;
using Core.UI.Chrome;
using Core.UI.Hosting;
using Core.UI.Dialogs;
using Mailbell.App.Views;
using Mailbell.Core.Presentation;
using Mailbell.Core.Model;
using Core.Platform.Linux;
using Mailbell.App.Adapters;
using Core.UI.Preferences;
using Avalonia.Automation;
using Avalonia.Threading;

namespace Mailbell.App;

internal sealed class ShellWindow : IAsyncDisposable
{
    private static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(30);

    internal const double MinimumWidth = 720;

    private readonly CoreHost _host;
    private readonly MailbellView _content;
    private readonly MailboxPresenter _presenter;
    private readonly IApplicationLogger _logger;
    private readonly CancellationTokenSource _lifetime = new();
    private readonly MailboxWatcher _watcher;
    private readonly Adapters.JsonPreferencesStore _preferencesStore;
    private readonly Core.State.MailPreferences _preferences;
    private readonly Core.Notifications.INotifier _notifier;
    private readonly AppearanceService _appearance;
    private int _shutdownStarted;
    private int _disposed;
    private int _windowClosed;

    internal ShellWindow(CoreHost host, CompositionRoot root)
    {
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(root);

        _host = host;
        _logger = root.Logger;
        _preferences = root.Preferences;
        _preferencesStore = root.PreferencesStore;
        _notifier = root.Notifier;
        _appearance = new AppearanceService(
            new JsonAppearanceStore(
                host.Paths.ConfigFile("appearance.json"),
                new HardenedAtomicFileWriterFactory(),
                new LinuxFileSystemAdapter()));
        _watcher = new MailboxWatcher(
            () => Dispatcher.UIThread.Post(() => _ = RefreshFromWatcherAsync()));
        Window = host.CreateWindow();
        using (var iconStream = AssetLoader.Open(new Uri("avares://mailbell/Assets/mailbell.png")))
        {
            Window.Icon = new WindowIcon(iconStream);
        }

        Window.Title = Program.DisplayName;
        Window.Width = 1_180;
        Window.Height = 760;
        Window.MinWidth = MinimumWidth;
        Window.MinHeight = 600;
        Window.CloseBehavior = CloseBehavior.Quit;

        _content = new MailbellView();
        _content.AttachHost(Window);
        _presenter = new MailboxPresenter(
            _content,
            root.Service,
            root.HomeDirectory,
            root.UserName,
            root.ExtraSources,
            root.Notifier,
            root.Logger,
            root.Preferences);

        Window.SetAbout(new AboutInfo(
            Program.DisplayName,
            Program.Version,
            "Mail Bell is a lightweight desktop viewer for local mbox mail on Debian. "
            + "It discovers system and home mailboxes, renders messages as plain text, remembers "
            + "read and hidden state, and notifies on new mail — fully offline, without modifying "
            + "any mailbox or using the network.\n\n"
            + "Author: Younes BENMOUSSA <younes.benmoussa@bit-crafts.com>\n\n"
            + "Licensed under GPL-3.0-or-later.",
            new Uri("https://github.com/benmoussa-younes/mailbell"),
            "GNU GPL v3.0 or later",
            new Uri("https://www.gnu.org/licenses/gpl-3.0.html")));
        Window.SetApplicationMenu(ApplicationMenu());
        Window.CommandInvoked += (sender, id) =>
        {
            if (string.Equals(id, "preferences", StringComparison.Ordinal))
            {
                _ = ShowPreferencesAsync();
                return;
            }

            _content.HandleCommand(id);
        };
        if (root.Notifier is Notifications.HostNotifier hostNotifier)
        {
            hostNotifier.Activated += () => Dispatcher.UIThread.Post(Show);
        }

        Window.Navigation.Push(Program.DisplayName, string.Empty, _content);
        Window.Opened += (_, _) => _ = InitializeAsync();
        Window.QuitRequested += ShutdownAsync;
        Window.Closed += (_, _) =>
        {
            Volatile.Write(ref _windowClosed, 1);
            _ = ShutdownAsync().AsTask();
        };
    }

    internal CoreWindow Window { get; }

    internal static CommandSet ApplicationMenu() => new(
    [
        new AppCommand("refresh", "Refresh", Shortcut: "F5"),
        new AppCommand("mark-all-read", "Mark all read"),
        new AppCommand("focus-search", "Search", Shortcut: "Ctrl+F"),
        new AppCommand("preferences", "Preferences\u2026"),
    ]);

    internal void Show()
    {
        if (Volatile.Read(ref _windowClosed) != 0 || Volatile.Read(ref _disposed) != 0)
        {
            return;
        }

        Window.ShowWindow();
        Window.Activate();
    }

    internal async ValueTask ShutdownAsync()
    {
        if (Interlocked.Exchange(ref _shutdownStarted, 1) == 1)
        {
            return;
        }

        await DisposeAsync().ConfigureAwait(true);
        if (Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            desktop.Shutdown();
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 1)
        {
            return;
        }

        _presenter.Stop();
        _watcher.Dispose();
        _lifetime.Cancel();
        try
        {
            if (_presenter.IsInitialized)
            {
                await _presenter.DeactivateAsync().ConfigureAwait(true);
            }

            await _presenter.DisposeAsync().ConfigureAwait(true);
        }
        catch (Exception exception)
        {
            _logger.Log(LogLevel.Warning, string.Concat("mailbell shutdown: ", exception.GetType().Name));
        }

        if (_notifier is IDisposable disposable)
        {
            disposable.Dispose();
        }

        _lifetime.Dispose();
    }

    private async Task InitializeAsync()
    {
        try
        {
            await _presenter.InitializeAsync(_lifetime.Token).ConfigureAwait(true);
            await _presenter.ActivateAsync(_lifetime.Token).ConfigureAwait(true);
        }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested)
        {
            return;
        }
        catch (Exception exception)
        {
            _content.SetError(exception.Message);
        }

        if (_lifetime.IsCancellationRequested)
        {
            return;
        }

        _watcher.Update(_presenter.LastScan?.Sources);
        _ = PollLoopAsync();
    }

    private async Task PollLoopAsync()
    {
        while (!_lifetime.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(PollInterval, _lifetime.Token).ConfigureAwait(true);
            }
            catch (OperationCanceledException)
            {
                return;
            }

            try
            {
                await _presenter.PollAsync().ConfigureAwait(true);
                _watcher.Update(_presenter.LastScan?.Sources);
            }
            catch (Exception exception)
            {
                _logger.Log(LogLevel.Warning, string.Concat("mailbell poll: ", exception.GetType().Name));
            }
        }
    }

    private async Task RefreshFromWatcherAsync()
    {
        try
        {
            await _presenter.RefreshAsync().ConfigureAwait(true);
            _watcher.Update(_presenter.LastScan?.Sources);
        }
        catch (Exception exception)
        {
            _logger.Log(LogLevel.Warning, string.Concat("mailbell watch: ", exception.GetType().Name));
        }
    }

    private async Task ShowPreferencesAsync()
    {
        try
        {
            IReadOnlyList<MailboxSourceInfo> sources = _presenter.LastScan?.Sources ?? [];
            var notifications = new StackPanel
            {
                Spacing = 8,
                Children =
                {
                    new CheckBox
                    {
                        Content = "Show desktop notifications",
                        IsChecked = _preferences.NotificationsEnabled,
                    },
                },
            };
            var notificationsBox = (CheckBox)notifications.Children[0];
            AutomationProperties.SetName(notificationsBox, "Show desktop notifications");
            notificationsBox.IsCheckedChanged += (_, _) =>
            {
                _preferences.NotificationsEnabled = notificationsBox.IsChecked == true;
                SavePreferences();
            };
            var mutedPanel = new StackPanel { Spacing = 6 };
            AutomationProperties.SetName(mutedPanel, "Muted sources");
            if (sources.Count == 0)
            {
                mutedPanel.Children.Add(new TextBlock { Text = "No sources to mute." });
            }
            else
            {
                foreach (var source in sources)
                {
                    var checkBox = new CheckBox
                    {
                        Content = source.Name,
                        IsChecked = _preferences.MutedSources.Contains(source.Path, StringComparer.Ordinal),
                    };
                    AutomationProperties.SetName(checkBox, string.Concat("Mute notifications for ", source.Name));
                    var path = source.Path;
                    checkBox.IsCheckedChanged += (_, _) =>
                    {
                        if (checkBox.IsChecked == true)
                        {
                            if (!_preferences.MutedSources.Contains(path, StringComparer.Ordinal))
                            {
                                _preferences.MutedSources.Add(path);
                            }
                        }
                        else
                        {
                            _preferences.MutedSources.RemoveAll(candidate => string.Equals(candidate, path, StringComparison.Ordinal));
                        }

                        SavePreferences();
                    };
                    mutedPanel.Children.Add(checkBox);
                }
            }

            var dialog = new PreferencesDialog(
                _appearance,
                new PreferencesSection("Notification settings", notifications),
                new PreferencesSection("Muted sources", new ScrollViewer
                {
                    MaxHeight = 220,
                    Content = mutedPanel,
                }));
            await dialog.ShowDialog(Window).ConfigureAwait(true);
        }
        catch (Exception exception)
        {
            _logger.Log(LogLevel.Warning, string.Concat("mailbell preferences: ", exception.GetType().Name));
        }
    }

    private void SavePreferences()
    {
        var saved = _preferencesStore.Save(_preferences);
        if (saved.TryGetError(out var error))
        {
            _logger.Log(LogLevel.Warning, string.Concat("mailbell preferences: ", error.Message));
        }
    }
}
