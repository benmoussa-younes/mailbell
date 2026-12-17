// SPDX-FileCopyrightText: 2026 Younes BENMOUSSA <younes.benmoussa@bit-crafts.com>
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Globalization;
using System.Text;
using System.Text.Json;
using Core.Results;
using Mailbell.App.Cli;
using Mailbell.Core.Mbox;
using Mailbell.Core.Model;
using Mailbell.Core.Services;
using Mailbell.Core.Sources;
using Mailbell.Core.State;

namespace Mailbell.App;

internal static class SelfTest
{
    internal static int Run(TextWriter output)
    {
        ArgumentNullException.ThrowIfNull(output);

        var failures = 0;
        Check(output, "version is not empty", !string.IsNullOrWhiteSpace(Program.Version), ref failures);
        Check(output, "cli parses list and source", CheckCli(), ref failures);
        Check(output, "mbox splits two messages", CheckSplit(), ref failures);
        Check(output, "parser decodes headers, quoted-printable and mboxrd", CheckQuotedPrintable(), ref failures);
        Check(output, "parser decodes base64, multipart html and attachments", CheckMultipart(), ref failures);
        Check(output, "message id ignores status headers and trailing blank lines", CheckIdentityStability(), ref failures);
        Check(output, "preview collapses whitespace", MailPreview.Summarize("  one \n two\tthree  ", 20) == "one two three", ref failures);
        Check(output, "service baselines, notifies new mail and persists state", CheckService(), ref failures);

        if (failures == 0)
        {
            output.WriteLine("SELF-TEST PASS");
            return 0;
        }

        return 1;
    }

    private static bool CheckCli()
    {
        var list = CliOptions.Parse(["--list", "--source", "/tmp/a.mbox"]);
        var show = CliOptions.Parse(["--show", "abc"]);
        var bad = CliOptions.Parse(["--nope"]);
        return list.Command == CliCommand.List &&
               list.Sources.Count == 1 &&
               list.Sources[0] == "/tmp/a.mbox" &&
               show.Command == CliCommand.Show &&
               show.ShowId == "abc" &&
               bad.Error is not null;
    }

    private static bool CheckSplit()
    {
        var data = Encoding.Latin1.GetBytes(
            string.Concat(
                "From a@example.test Mon Jan  1 00:00:00 2026\n",
                "Subject: first\n",
                "\n",
                "first body\n",
                "\n",
                "From b@example.test Tue Jan  2 00:00:00 2026\n",
                "Subject: second\n",
                "\n",
                "second body\n"));
        var messages = MboxReader.Split(data);
        return messages.Count == 2 &&
               messages[0].Index == 0 &&
               messages[1].Index == 1;
    }

    private static bool CheckQuotedPrintable()
    {
        var sample = string.Concat(
            "From audit@example.test Mon Jan  1 00:00:00 2026\n",
            "From: Audit <audit@example.test>\n",
            "Subject: =?UTF-8?Q?Rapport_de_s=C3=A9curit=C3=A9?=\n",
            "Date: Mon, 01 Jan 2026 00:00:00 +0000\n",
            "Content-Type: text/plain; charset=utf-8\n",
            "Content-Transfer-Encoding: quoted-printable\n",
            "\n",
            "Line one =\n",
            "continued=0A>From the mbox escape\n");
        var parsed = ParseFirst(sample);
        return parsed.Subject == "Rapport de sécurité" &&
               parsed.Body.Contains("Line one continued", StringComparison.Ordinal) &&
               parsed.Body.Contains("\nFrom the mbox escape", StringComparison.Ordinal);
    }

    private static bool CheckMultipart()
    {
        var sample = string.Concat(
            "From cron@example.test Mon Jan  1 00:00:00 2026\n",
            "From: root@example.test\n",
            "Subject: report\n",
            "MIME-Version: 1.0\n",
            "Content-Type: multipart/mixed; boundary=\"outer\"\n",
            "\n",
            "--outer\n",
            "Content-Type: text/html; charset=utf-8\n",
            "Content-Transfer-Encoding: base64\n",
            "\n",
            Convert.ToBase64String(Encoding.UTF8.GetBytes("<html><body><p>Hello &amp; welcome</p><script>bad()</script></body></html>")),
            "\n--outer\n",
            "Content-Type: text/plain; name=\"report.txt\"\n",
            "Content-Disposition: attachment; filename=\"report.txt\"\n",
            "\n",
            "attached\n",
            "--outer--\n");
        var parsed = ParseFirst(sample);
        return parsed.IsHtmlConverted &&
               parsed.Body.Contains("Hello & welcome", StringComparison.Ordinal) &&
               !parsed.Body.Contains("bad()", StringComparison.Ordinal) &&
               parsed.Attachments.Count == 1 &&
               parsed.Attachments[0] == "report.txt";
    }

    private static bool CheckIdentityStability()
    {
        var original = string.Concat(
            "From a@example.test Mon Jan  1 00:00:00 2026\n",
            "From: a@example.test\n",
            "Subject: stable\n",
            "\n",
            "body\n\n");
        var withStatus = string.Concat(
            "From a@example.test Mon Jan  1 00:00:00 2026\n",
            "From: a@example.test\n",
            "Subject: stable\n",
            "Status: RO\n",
            "X-Status: A\n",
            "\n",
            "body\n");
        var first = ParseFirst(original).MessageId;
        var second = ParseFirst(withStatus).MessageId;
        return string.Equals(first, second, StringComparison.Ordinal);
    }

    private static bool CheckService()
    {
        var path = "/home/test/Mail/system";
        var first = string.Concat(
            "From a@example.test Mon Jan  1 00:00:00 2026\n",
            "From: a@example.test\n",
            "Subject: first\n",
            "\n",
            "body one\n");
        var files = new MemoryFileSystem();
        files.Files[path] = Encoding.UTF8.GetBytes(first);
        var store = new MemoryStateStore();
        var service = new MailboxService(
            files,
            store,
            new FixedTimeProvider(new DateTimeOffset(2026, 1, 1, 12, 0, 0, TimeSpan.Zero)));
        var sources = new[] { new MailboxSource("Mail/system", path) };

        var baseline = service.Scan(sources);
        if (!baseline.TryGetValue(out var firstScan) || firstScan.Messages.Count != 1 || firstScan.NewMessages.Count != 0)
        {
            return false;
        }

        var second = string.Concat(
            first,
            "\nFrom b@example.test Tue Jan  2 00:00:00 2026\n",
            "From: b@example.test\n",
            "Subject: second\n",
            "\n",
            "body two\n");
        files.Files[path] = Encoding.UTF8.GetBytes(second);
        var next = service.Scan(sources);
        if (!next.TryGetValue(out var secondScan) || secondScan.Messages.Count != 2 || secondScan.NewMessages.Count != 1)
        {
            return false;
        }

        var id = secondScan.NewMessages[0].Id;
        if (!service.MarkRead(id, true).IsSuccess)
        {
            return false;
        }

        var reloaded = new MailboxService(files, store).Scan(sources);
        return reloaded.TryGetValue(out var thirdScan) &&
               thirdScan.Messages.Single(message => message.Id == id).IsRead;
    }

    private static ParsedMessage ParseFirst(string sample)
    {
        var data = Encoding.UTF8.GetBytes(sample);
        var messages = MboxReader.Split(data);
        var raw = messages[0];
        return MboxMessageParser.Parse("/tmp/sample", raw, data.AsSpan(raw.Offset, raw.Length));
    }

    private static void Check(TextWriter output, string name, bool passed, ref int failures)
    {
        if (!passed)
        {
            output.WriteLine(string.Concat("SELF-TEST FAIL: ", name));
            failures++;
        }
    }

    private sealed class MemoryFileSystem : IMailboxFileSystem
    {
        internal Dictionary<string, byte[]> Files { get; } = new(StringComparer.Ordinal);

        public Result<byte[]> ReadAllBytes(string path, long maxBytes)
        {
            if (!Files.TryGetValue(path, out var data))
            {
                return Result<byte[]>.Failure(new CoreError(
                    MailboxErrorCodes.SourceUnreadable,
                    "The source does not exist."));
            }

            return data.Length > maxBytes
                ? Result<byte[]>.Failure(new CoreError(
                    MailboxErrorCodes.SourceTooLarge,
                    "The source is above the size limit."))
                : Result<byte[]>.Success(data.ToArray());
        }

        public Result<bool> Exists(string path) =>
            Result<bool>.Success(Files.ContainsKey(path));

        public Result<IReadOnlyList<string>> ListFiles(string directory) =>
            Result<IReadOnlyList<string>>.Success([]);
    }

    private sealed class MemoryStateStore : IMailboxStateStore
    {
        private byte[]? _content;

        public Result<MailState> Load()
        {
            if (_content is null)
            {
                return Result<MailState>.Success(new MailState());
            }

            var state = JsonSerializer.Deserialize(_content, MailStateJsonContext.Default.MailState);
            return state is null
                ? Result<MailState>.Failure(new CoreError(
                    MailboxErrorCodes.StateUnreadable,
                    "The state is empty."))
                : Result<MailState>.Success(state);
        }

        public Result<bool> Save(MailState state)
        {
            _content = JsonSerializer.SerializeToUtf8Bytes(state, MailStateJsonContext.Default.MailState);
            return Result<bool>.Success(true);
        }
    }

    private sealed class FixedTimeProvider : TimeProvider
    {
        private readonly DateTimeOffset _now;

        internal FixedTimeProvider(DateTimeOffset now) => _now = now;

        public override DateTimeOffset GetUtcNow() => _now;

        public override string ToString() => _now.ToString("O", CultureInfo.InvariantCulture);
    }
}
