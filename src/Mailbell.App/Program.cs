// SPDX-FileCopyrightText: 2026 Younes BENMOUSSA <younes.benmoussa@bit-crafts.com>
// SPDX-License-Identifier: GPL-3.0-or-later

using Avalonia;
using Core.Platform;
using Core.Platform.Linux;
using Core.UI.Hosting;
using Mailbell.App.Adapters;
using Mailbell.App.Cli;

namespace Mailbell.App;

internal static class Program
{
    internal const string ApplicationId = "mailbell";

    internal const string Vendor = "benmoussa";

    internal const string Application = "mailbell";

    internal const string DisplayName = "Mail Bell";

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
        if (args.Length == 0)
        {
            Console.Out.WriteLine(CliParser.Usage);
            return 0;
        }

        if (args.Length == 1 && string.Equals(args[0], "--graphics", StringComparison.Ordinal))
        {
            return RunGraphics();
        }

        if (string.Equals(args[0], "--graphics", StringComparison.Ordinal))
        {
            Console.Error.WriteLine("mailbell: --graphics takes no other argument.");
            return 2;
        }

        return CliRunner.Run(args, Console.Out, Console.Error);
    }

    private static int RunGraphics()
    {
        if (!StateDirectoryGuard.Ensure(StateDirectoryGuard.StateDirectory(), out var directoryError))
        {
            Console.Error.WriteLine(string.Concat("mailbell: ", directoryError?.Message));
            return 1;
        }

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

            StartDesktopLifetime(BuildAvaloniaApp(), []);
        }
        finally
        {
            Host = null;
            host.ShutdownAsync().AsTask().GetAwaiter().GetResult();
        }

        return 0;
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

    private static CoreHostOptions HostOptions(bool singleInstance) => new(
        Vendor,
        Application,
        SingleInstance: singleInstance,
        Platform: new CorePlatform(new XdgPathResolver(), new MailbellHostServices()),
        IncludeUserInSingleInstanceName: false);
}
