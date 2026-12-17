// SPDX-FileCopyrightText: 2026 Younes BENMOUSSA <younes.benmoussa@bit-crafts.com>
// SPDX-License-Identifier: GPL-3.0-or-later

using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using Core.UI.Hosting;
using Mailbell.App.Cli;

namespace Mailbell.App;

public partial class App : CoreApplication
{
    private ShellWindow? _shell;

    protected override string ApplicationId => Program.ApplicationId;

    public override void Initialize()
    {
        base.Initialize();
        AvaloniaXamlLoader.Load(this);
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop &&
            Program.Host is { } host)
        {
            host.Attach(this);
            var options = CliOptions.Parse(Environment.GetCommandLineArgs().Skip(1).ToArray());
            var root = new CompositionRoot(host, Program.HomeDirectory, Program.UserName, options.Sources);
            var shell = new ShellWindow(host, root);
            _shell = shell;

            desktop.ShutdownMode = ShutdownMode.OnExplicitShutdown;
            desktop.MainWindow = shell.Window;

            host.ActivationRequested += () => Dispatcher.UIThread.Post(() => shell.Show());
            host.Activated += _ => Dispatcher.UIThread.Post(() => shell.Show());
        }

        base.OnFrameworkInitializationCompleted();
    }
}
