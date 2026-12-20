// SPDX-FileCopyrightText: 2026 Younes BENMOUSSA <younes.benmoussa@bit-crafts.com>
// SPDX-License-Identifier: GPL-3.0-or-later

using Mailbell.App.Adapters;

namespace Mailbell.App.Tests;

public sealed class StateDirectoryTests : IDisposable
{
    private readonly string _root;

    public StateDirectoryTests()
    {
        _root = Path.Combine(Path.GetTempPath(), "mailbell-state-dir-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_root);
    }

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    [Fact]
    public void An_xdg_state_home_owned_by_the_effective_user_is_used()
    {
        var directory = StateDirectoryGuard.ResolveStateDirectory(
            StateDirectoryGuard.CurrentUserId,
            "/unused-home",
            _root);

        Assert.Equal(Path.Combine(_root, "benmoussa", "mailbell"), directory);
    }

    [Fact]
    public void Relative_foreign_and_file_xdg_state_homes_are_ignored()
    {
        var fallback = Path.Combine("/home/tester", ".local", "state", "benmoussa", "mailbell");
        Assert.Equal(
            fallback,
            StateDirectoryGuard.ResolveStateDirectory(424242, "/home/tester", "/tmp"));
        Assert.Equal(
            fallback,
            StateDirectoryGuard.ResolveStateDirectory(424242, "/home/tester", "relative/state"));

        var file = Path.Combine(_root, "not-a-directory");
        File.WriteAllText(file, "x");
        Assert.Equal(
            fallback,
            StateDirectoryGuard.ResolveStateDirectory(424242, "/home/tester", file));
    }

    [Fact]
    public void The_root_user_resolves_root_state_and_ignores_a_caller_owned_xdg_directory()
    {
        var home = StateDirectoryGuard.EffectiveHome(0);
        var directory = StateDirectoryGuard.ResolveStateDirectory(0, home, _root);

        Assert.Equal("/root", home);
        Assert.Equal("/root/.local/state/benmoussa/mailbell", directory);
    }

    [Fact]
    public void The_state_directory_ignores_sudo_user()
    {
        var savedSudoUser = Environment.GetEnvironmentVariable("SUDO_USER");
        var savedStateHome = Environment.GetEnvironmentVariable("XDG_STATE_HOME");
        try
        {
            Environment.SetEnvironmentVariable("SUDO_USER", "root");
            Environment.SetEnvironmentVariable("XDG_STATE_HOME", null);
            var expected = Path.Combine(
                StateDirectoryGuard.EffectiveHome(StateDirectoryGuard.CurrentUserId),
                ".local",
                "state",
                "benmoussa",
                "mailbell");

            var directory = StateDirectoryGuard.StateDirectory();

            Assert.Equal(expected, directory);
            Assert.DoesNotContain("/root/", directory, StringComparison.Ordinal);
        }
        finally
        {
            Environment.SetEnvironmentVariable("SUDO_USER", savedSudoUser);
            Environment.SetEnvironmentVariable("XDG_STATE_HOME", savedStateHome);
        }
    }
}
