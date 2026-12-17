// SPDX-FileCopyrightText: 2026 Younes BENMOUSSA <younes.benmoussa@bit-crafts.com>
// SPDX-License-Identifier: GPL-3.0-or-later

using Avalonia;
using Core.Diagnostics;
using Core.Platform;
using Core.Platform.Linux;
using Core.Security;
using Core.UI.Hosting;
using Mailbell.App.Adapters;
using Mailbell.App.Cli;

namespace Mailbell.App;

internal static class Program
{
    internal const string ApplicationId = "mailbell";

    internal const string Vendor = "benmoussa";

    internal const string Application = "mailbell";

    internal static CoreHost? Host { get; private set; }

    public static string Version { get; } = ReadVersion();

    public static string HomeDirectory { get; } = ResolveHome();

    public static string UserName => Environment.UserName;

    internal static Action<AppBuilder, string[]> StartDesktopLifetime { get; set; } =
        static (builder, arguments) => builder.StartWithClassicDesktopLifetime(arguments);

    private static string ReadVersion()
    {
        var version = typeof(Program).Assembly.GetName().Version;
        return version is null ? "0.0.0" : $"{version.Major}.{version.Minor}.{version.Build}";
    }

    private static string ResolveHome()
    {
        var home = Environment.GetEnvironmentVariable("HOME");
        if (!string.IsNullOrWhiteSpace(home))
        {
            return home;
        }

        var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        return string.IsNullOrWhiteSpace(profile) ? "/" : profile;
    }

    [STAThread]
    public static int Main(string[] args)
    {
        ArgumentNullException.ThrowIfNull(args);

        var options = CliOptions.Parse(args);
        if (options.Error is not null)
        {
            Console.Error.WriteLine(string.Concat("mailbell: ", options.Error));
            PrintUsage();
            return 2;
        }

        return options.Command switch
        {
            CliCommand.Help => PrintUsageAndReturn(0),
            CliCommand.Version => PrintVersionAndReturn(),
            CliCommand.SelfTest => SelfTest.Run(Console.Out),
            CliCommand.List or CliCommand.Show => RunCli(options),
            _ => RunGui(args),
        };
    }

    private static int PrintUsageAndReturn(int code)
    {
        PrintUsage();
        return code;
    }

    private static int PrintVersionAndReturn()
    {
        PrintVersion();
        return 0;
    }

    private static int RunGui(string[] args)
    {
        EnsureRuntimeDirectory();

        var created = CoreHost.Create(HostOptions(singleInstance: true));
        if (created.TryGetError(out var hostError))
        {
            Console.Error.WriteLine(string.Concat("mailbell: ", hostError.Message));
            return 1;
        }

        var host = created.Value;
        Host = host;
        try
        {
            if (!host.TryStart())
            {
                return 0;
            }

            StartDesktopLifetime(BuildAvaloniaApp(), args);
        }
        finally
        {
            Host = null;
            host.ShutdownAsync().AsTask().GetAwaiter().GetResult();
        }

        return 0;
    }

    private static int RunCli(CliOptions options)
    {
        var created = CoreHost.Create(HostOptions(singleInstance: false));
        if (created.TryGetError(out var hostError))
        {
            Console.Error.WriteLine(string.Concat("mailbell: ", hostError.Message));
            return 1;
        }

        var host = created.Value;
        try
        {
            var root = new CompositionRoot(host, HomeDirectory, UserName, options.Sources);
            var runner = new CliRunner(root.Service, root.HomeDirectory, root.UserName, root.ExtraSources);
            return options.Command == CliCommand.Show
                ? runner.RunShow(options.ShowId ?? string.Empty, Console.Out, Console.Error)
                : runner.RunList(Console.Out, Console.Error);
        }
        catch (Exception exception)
        {
            host.Logger.Log(
                LogLevel.Error,
                SecretRedaction.Scrub(string.Concat("cli: ", exception.GetType().Name, ": ", exception.Message)));
            host.CrashLog.Write(exception, "cli");
            Console.Error.WriteLine("mailbell: the command failed unexpectedly.");
            return 1;
        }
        finally
        {
            host.ShutdownAsync().AsTask().GetAwaiter().GetResult();
        }
    }

    internal static string SingleInstanceSocketPath(string runtimeDirectory) =>
        Path.Combine(runtimeDirectory, Vendor, string.Concat(Application, ".socket"));

    internal static string? EnsureRuntimeDirectory()
    {
        if (Environment.GetEnvironmentVariable("XDG_RUNTIME_DIR") is { Length: > 0 } existing)
        {
            return existing;
        }

        var stateHome = Environment.GetEnvironmentVariable("XDG_STATE_HOME");
        if (string.IsNullOrEmpty(stateHome))
        {
            var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            if (string.IsNullOrEmpty(home))
            {
                return null;
            }

            stateHome = Path.Combine(home, ".local", "state");
        }

        var directory = Path.Combine(stateHome, "benmoussa", "mailbell", "run");
        Directory.CreateDirectory(directory);
        File.SetUnixFileMode(
            directory,
            UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        Environment.SetEnvironmentVariable("XDG_RUNTIME_DIR", directory);
        return directory;
    }

    internal static AppBuilder BuildAvaloniaApp() =>
        CoreAppBuilder.Configure<App>(ApplicationId)
            .With(WaylandOptions())
            .LogToTrace();

    internal static WaylandPlatformOptions WaylandOptions() => new() { AppId = ApplicationId };

    internal static void PrintUsage()
    {
        Console.WriteLine("Mailbell");
        Console.WriteLine();
        Console.WriteLine("Usage:");
        Console.WriteLine("  mailbell                         start the GUI");
        Console.WriteLine("  mailbell --source <path>         add an mbox file to the sources");
        Console.WriteLine("  mailbell --list                  print one line per message without a display");
        Console.WriteLine("  mailbell --show <id>             print one message without a display");
        Console.WriteLine("  mailbell --self-test             run the display-free self-test");
        Console.WriteLine("  mailbell --version               print the version");
        Console.WriteLine("  mailbell --help                  print this text");
    }

    internal static void PrintVersion()
    {
        Console.WriteLine(string.Concat("Mailbell ", Version));
        Console.WriteLine("Copyright (C) 2026 Younes BENMOUSSA <younes.benmoussa@bit-crafts.com>");
        Console.WriteLine("License GPL-3.0-or-later: GNU GPL v3 or later <https://www.gnu.org/licenses/gpl-3.0.html>.");
        Console.WriteLine("This is free software: you may change and redistribute it. There is NO WARRANTY.");
    }

    private static CoreHostOptions HostOptions(bool singleInstance) => new(
        Vendor,
        Application,
        SingleInstance: singleInstance,
        Platform: new CorePlatform(new XdgPathResolver(), new MailbellHostServices()),
        IncludeUserInSingleInstanceName: false);
}
