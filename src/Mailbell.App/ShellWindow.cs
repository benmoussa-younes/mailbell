// SPDX-FileCopyrightText: 2026 Younes BENMOUSSA <younes.benmoussa@bit-crafts.com>
// SPDX-License-Identifier: GPL-3.0-or-later

using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Core.Diagnostics;
using Core.Mvp.Presentation;
using Core.Mvp.Services;
using Core.UI.Chrome;
using Core.UI.Dialogs;
using Core.UI.Hosting;
using Mailbell.App.Views;
using Mailbell.Core.Presentation;

namespace Mailbell.App;

internal sealed class ShellWindow : IAsyncDisposable
{
    private static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(5);

    private readonly CoreHost _host;
    private readonly MailbellView _content;
    private readonly MailboxPresenter _presenter;
    private readonly IApplicationLogger _logger;
    private readonly CancellationTokenSource _lifetime = new();
    private int _shutdownStarted;
    private int _disposed;

    internal ShellWindow(CoreHost host, CompositionRoot root)
    {
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(root);

        _host = host;
        _logger = root.Logger;
        Window = host.CreateWindow();
        Window.Title = "Mailbell";
        Window.Width = 1_180;
        Window.Height = 760;
        Window.MinWidth = 720;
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
            root.Logger);

        Window.SetApplicationMenu(ApplicationMenu());
        Window.CommandInvoked += (_, id) => _content.HandleCommand(id);
        Window.SetAbout(new AboutInfo(
            "Mailbell",
            Program.Version,
            string.Concat(
                "Copyright (C) 2026 Younes BENMOUSSA <younes.benmoussa@bit-crafts.com>\n\n",
                "This program is free software: you can redistribute it and/or modify it under the terms of the GNU General Public License as published by the Free Software Foundation, either version 3 of the License, or (at your option) any later version.\n\n",
                "This program is distributed in the hope that it will be useful, but WITHOUT ANY WARRANTY; without even the implied warranty of MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE."),
            new Uri("https://github.com/benmoussa-younes/mailbell"),
            "GNU GPL v3.0 or later",
            new Uri("https://www.gnu.org/licenses/gpl-3.0.html")));

        Window.Navigation.Push("Mailbell", string.Empty, _content);
        Window.Opened += (_, _) => _ = InitializeAsync();
        Window.QuitRequested += ShutdownAsync;
        Window.Closed += (_, _) => _ = DisposeAsync().AsTask();
    }

    internal CoreWindow Window { get; }

    internal static CommandSet ApplicationMenu() => new(
    [
        new AppCommand("refresh", "Refresh", Shortcut: "F5"),
        new AppCommand("mark-all-read", "Mark all read"),
        new AppCommand("focus-search", "Search", Shortcut: "Ctrl+F"),
    ]);

    internal void Show()
    {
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
            }
            catch (Exception exception)
            {
                _logger.Log(LogLevel.Warning, string.Concat("mailbell poll: ", exception.GetType().Name));
            }
        }
    }
}
