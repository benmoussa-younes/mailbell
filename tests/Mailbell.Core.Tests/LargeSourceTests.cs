// SPDX-FileCopyrightText: 2026 Younes BENMOUSSA <younes.benmoussa@bit-crafts.com>
// SPDX-License-Identifier: GPL-3.0-or-later

using Core.Results;
using Mailbell.Core.Model;
using Mailbell.Core.Services;
using Mailbell.Core.Sources;
using Mailbell.Core.Tests.Fakes;

namespace Mailbell.Core.Tests;

public sealed class LargeSourceTests
{
    [Fact]
    public void A_source_above_the_old_cap_scans_and_reads_through_bounded_slices()
    {
        var block = BuildBlock();
        var blockBytes = System.Text.Encoding.UTF8.GetBytes(block);
        var repeats = (32 * 1024 * 1024 / blockBytes.Length) + 1;
        var files = new SyntheticLargeFileSystem(blockBytes, (long)blockBytes.Length * repeats);
        var service = new MailboxService(files, new MemoryStateStore());
        var sources = new[] { new MailboxSource("Large", "/var/mail/large") };

        var scanned = service.Scan(sources);

        Assert.True(scanned.TryGetValue(out var scan));
        Assert.True(files.Size > 32L * 1024 * 1024);
        Assert.Equal(0, files.FullReads);
        Assert.True(files.SliceCalls > 0);
        Assert.True(files.MaxSliceLength <= 256 * 1024);
        Assert.NotEmpty(scan.Messages);
        Assert.True(scan.Messages.Count <= MailboxService.MaxMessages);

        var last = scan.Messages.OrderBy(static message => message.Index).Last();
        var content = service.ReadMessage(last.SourcePath, last.Id);
        Assert.True(content.TryGetValue(out var read));
        Assert.StartsWith("synthetic", read.Subject, StringComparison.Ordinal);
    }

    [Fact]
    public void Body_search_on_a_large_source_uses_bounded_slices_not_a_full_read()
    {
        var blockBytes = System.Text.Encoding.UTF8.GetBytes(BuildBlock());
        var repeats = (32 * 1024 * 1024 / blockBytes.Length) + 1;
        var files = new SyntheticLargeFileSystem(blockBytes, (long)blockBytes.Length * repeats);
        var service = new MailboxService(files, new MemoryStateStore());
        var sources = new[] { new MailboxSource("Large", "/var/mail/large") };
        var scan = service.Scan(sources);
        Assert.True(scan.TryGetValue(out var snapshot));
        var candidates = snapshot.Messages
            .Take(3)
            .Select(static message => new MailboxMessageCandidate(message.SourcePath, message.Id))
            .ToArray();

        var matches = service.FindBodyMatches("xxxx", candidates);

        Assert.True(matches.TryGetValue(out var found));
        Assert.Equal(candidates.Length, found.Count);
        Assert.Equal(0, files.FullReads);
        Assert.True(files.SliceCalls > 0);
    }

    [Fact]
    public void A_source_above_the_new_cap_is_refused()
    {
        var blockBytes = System.Text.Encoding.UTF8.GetBytes(BuildBlock());
        var files = new SyntheticLargeFileSystem(blockBytes, MailboxService.MaxSourceBytes + 1);
        var service = new MailboxService(files, new MemoryStateStore());

        var scanned = service.Scan([new MailboxSource("Large", "/var/mail/large")]);

        Assert.True(scanned.TryGetValue(out var scan));
        var source = Assert.Single(scan.Sources);
        Assert.False(source.IsReadable);
        Assert.Contains("size limit", source.Error, StringComparison.Ordinal);
    }

    private static string BuildBlock()
    {
        var body = new string('x', 8000);
        var builder = new System.Text.StringBuilder();
        for (var index = 0; index < 8; index++)
        {
            builder.Append("From a@example.test Mon Jan  1 00:00:00 2026\n");
            builder.Append("From: Alice <alice@example.test>\n");
            builder.Append("To: Bob <bob@example.test>\n");
            builder.Append("Subject: synthetic ").Append(index).Append('\n');
            builder.Append("Date: Thu, 01 Jan 2026 10:00:00 +0000\n\n");
            builder.Append(body).Append(" ").Append(index).Append("\n\n");
        }

        return builder.ToString();
    }

    private sealed class SyntheticLargeFileSystem : IMailboxFileSystem
    {
        private readonly byte[] _block;
        private readonly long _size;

        internal SyntheticLargeFileSystem(byte[] block, long size)
        {
            _block = block;
            _size = size;
        }

        internal long Size => _size;

        internal int FullReads { get; private set; }

        internal int SliceCalls { get; private set; }

        internal int MaxSliceLength { get; private set; }

        public Result<byte[]> ReadAllBytes(string path, long maxBytes)
        {
            FullReads++;
            return _size > maxBytes
                ? Result<byte[]>.Failure(new CoreError(
                    MailboxErrorCodes.SourceTooLarge,
                    "The source 'large' is above the size limit and was skipped."))
                : Result<byte[]>.Failure(new CoreError(
                    MailboxErrorCodes.SourceUnreadable,
                    "A full read was not expected."));
        }

        public Result<byte[]> ReadSlice(string path, long offset, long length, long maxBytes)
        {
            SliceCalls++;
            MaxSliceLength = (int)Math.Max(MaxSliceLength, length);
            if (offset < 0 || length < 0 || offset + length > _size || _size > maxBytes)
            {
                return Result<byte[]>.Failure(new CoreError(
                    MailboxErrorCodes.SourceUnreadable,
                    "The source changed while reading."));
            }

            var data = new byte[(int)length];
            var written = 0;
            var sourcePosition = (int)(offset % _block.Length);
            while (written < data.Length)
            {
                var copy = Math.Min(_block.Length - sourcePosition, data.Length - written);
                _block.AsSpan(sourcePosition, copy).CopyTo(data.AsSpan(written));
                written += copy;
                sourcePosition = 0;
            }

            return Result<byte[]>.Success(data);
        }

        public Result<bool> Exists(string path) => Result<bool>.Success(string.Equals(path, "/var/mail/large", StringComparison.Ordinal));

        public Result<MailboxFileStatus> GetStatus(string path) =>
            Result<MailboxFileStatus>.Success(string.Equals(path, "/var/mail/large", StringComparison.Ordinal)
                ? new MailboxFileStatus(MailboxEntryKind.RegularFile, _size, 1, 1, 1)
                : new MailboxFileStatus(MailboxEntryKind.Missing, 0, 0, 0, 0));

        public Result<IReadOnlyList<string>> ListFiles(string directory) => Result<IReadOnlyList<string>>.Success([]);

        public Result<IReadOnlyList<MailboxDirectoryEntry>> ListEntries(string directory) =>
            Result<IReadOnlyList<MailboxDirectoryEntry>>.Success([]);
    }
}
