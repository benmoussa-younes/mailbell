// SPDX-FileCopyrightText: 2026 Younes BENMOUSSA <younes.benmoussa@bit-crafts.com>
// SPDX-License-Identifier: GPL-3.0-or-later


namespace Mailbell.App.Tests;

public sealed class ApplicationTests
{
    [Fact]
    public void The_application_menu_offers_refresh_mark_all_and_search()
    {
        var menu = ShellWindow.ApplicationMenu();

        var ids = menu.Commands.Select(command => command.Id).ToArray();
        Assert.Contains("refresh", ids);
        Assert.Contains("mark-all-read", ids);
        Assert.Contains("focus-search", ids);
        Assert.Contains("preferences", ids);
    }

    [Fact]
    public void A_missing_runtime_directory_is_created_owner_only_under_the_state_home()
    {
        var root = Path.Combine(Path.GetTempPath(), "mailbell-runtime-" + Guid.NewGuid().ToString("N"));
        var savedRuntime = Environment.GetEnvironmentVariable("XDG_RUNTIME_DIR");
        var savedState = Environment.GetEnvironmentVariable("XDG_STATE_HOME");
        try
        {
            Environment.SetEnvironmentVariable("XDG_RUNTIME_DIR", null);
            Environment.SetEnvironmentVariable("XDG_STATE_HOME", root);

            var directory = Program.EnsureRuntimeDirectory();

            Assert.NotNull(directory);
            Assert.Equal(Path.Combine(root, "benmoussa", "mailbell", "run"), directory);
            Assert.Equal(directory, Environment.GetEnvironmentVariable("XDG_RUNTIME_DIR"));
            Assert.Equal(
                UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute,
                File.GetUnixFileMode(directory));
        }
        finally
        {
            Environment.SetEnvironmentVariable("XDG_RUNTIME_DIR", savedRuntime);
            Environment.SetEnvironmentVariable("XDG_STATE_HOME", savedState);
            if (Directory.Exists(root))
            {
                Directory.Delete(root, recursive: true);
            }
        }
    }

    [Fact]
    public void The_single_instance_socket_uses_the_vendor_directory()
    {
        var runtime = Path.Combine(Path.GetTempPath(), "mailbell-runtime");

        var path = Program.SingleInstanceSocketPath(runtime);

        Assert.Equal(Path.Combine(runtime, "benmoussa", "mailbell.socket"), path);
        var services = new Mailbell.App.Adapters.MailbellHostServices();
        var instance = Assert.IsType<global::Core.Platform.Linux.SingleInstanceLock>(
            services.CreateSingleInstance(Path.Combine(runtime, "benmoussa-mailbell.socket")));
        Assert.Equal(path, instance.SocketPath);
    }

    [Fact]
    public async Task The_host_notifier_forwards_to_the_system_notifier()
    {
        var inner = new FakeSystemNotifier();
        var notifier = new Mailbell.App.Notifications.HostNotifier(inner);

        await notifier.NotifyAsync("Mailbell", "body");

        Assert.Equal(("Mailbell", "body"), Assert.Single(inner.Notifications));
    }

    private sealed class FakeSystemNotifier : global::Core.Notifications.ISystemNotifier
    {
        internal List<(string Title, string Body)> Notifications { get; } = [];

        public ValueTask NotifyAsync(string title, string body, CancellationToken cancellationToken = default)
        {
            Notifications.Add((title, body));
            return ValueTask.CompletedTask;
        }
    }

    [Fact]
    public void The_window_minimum_width_is_compact_friendly()
    {
        Assert.Equal(720, ShellWindow.MinimumWidth);
    }

    [Fact]
    public void The_host_notifier_keeps_the_application_name()
    {
        var services = new Mailbell.App.Adapters.MailbellHostServices();
        var notifier = Assert.IsType<Mailbell.App.Notifications.DesktopSystemNotifier>(
            services.CreateNotifier("mailbell"));

        Assert.Equal("Mail Bell", notifier.ApplicationName);
    }

    [Fact]
    public void An_existing_runtime_directory_is_kept()
    {
        var root = Path.Combine(Path.GetTempPath(), "mailbell-existing-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var saved = Environment.GetEnvironmentVariable("XDG_RUNTIME_DIR");
        try
        {
            Environment.SetEnvironmentVariable("XDG_RUNTIME_DIR", root);

            Assert.Equal(root, Program.EnsureRuntimeDirectory());
            Assert.True(Directory.Exists(root));
        }
        finally
        {
            Environment.SetEnvironmentVariable("XDG_RUNTIME_DIR", saved);
            Directory.Delete(root, recursive: true);
        }
    }
}
