using System.Security.Cryptography;
using System.Text;
using EchoClip.Core.Models;
using EchoClip.Core.Search;
using EchoClip.Core.Storage;
using Microsoft.Data.Sqlite;

namespace EchoClip.Core.Tests;

public sealed class StoreTests
{
    private static readonly DateTimeOffset Start = new(2026, 5, 1, 8, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Capture_DeduplicatesAndIncrementsCopyCount()
    {
        using var directory = new TestDirectory();
        var time = new ManualTimeProvider(Start);
        using var store = CreateStore(directory, time);

        var first = store.Capture("hello\r\nworld");
        time.Advance(TimeSpan.FromMinutes(3));
        var duplicate = store.Capture("hello\nworld");

        Assert.Equal(CaptureStatus.Added, first.Status);
        Assert.Equal(CaptureStatus.Duplicate, duplicate.Status);
        Assert.Equal(first.Item!.Id, duplicate.Item!.Id);
        Assert.Equal("hello\r\nworld", duplicate.Item.Content);
        Assert.Equal(2, duplicate.Item.CopyCount);
        Assert.Equal(1, store.Count);
    }

    [Fact]
    public void Capture_IgnoresBlankAndOversizedTextWithoutStoringIt()
    {
        using var directory = new TestDirectory();
        using var store = CreateStore(directory, new ManualTimeProvider(Start),
            new HistoryOptions { MaxTextLength = 5 });

        Assert.Equal(CaptureStatus.Ignored, store.Capture(" \r\n\t ").Status);
        Assert.Null(store.Capture(null).Item);
        Assert.Equal(CaptureStatus.TooLong, store.Capture("123456").Status);
        Assert.Equal(0, store.Count);
    }

    [Fact]
    public void Capture_PrunesOldUnpinnedButNeverPinnedItems()
    {
        using var directory = new TestDirectory();
        var time = new ManualTimeProvider(Start);
        using var store = CreateStore(directory, time,
            new HistoryOptions { MaxHistoryItems = 2, RetentionDays = 1 });

        var one = store.Capture("one")!;
        time.Advance(TimeSpan.FromMinutes(1));
        var two = store.Capture("two")!;
        time.Advance(TimeSpan.FromMinutes(1));
        store.SetPinned(two.Item!.Id, true);
        var three = store.Capture("three")!;
        time.Advance(TimeSpan.FromMinutes(1));
        var four = store.Capture("four")!;

        // Pinned "two" is exempt; the two newest unpinned items are "four" and "three".
        Assert.Null(store.Get(one.Item!.Id));
        Assert.NotNull(store.Get(two.Item!.Id));
        Assert.NotNull(store.Get(three.Item!.Id));
        Assert.NotNull(store.Get(four.Item!.Id));

        time.Advance(TimeSpan.FromDays(2));
        store.Capture("fresh");
        Assert.NotNull(store.Get(two.Item!.Id));
        Assert.Null(store.Get(three.Item!.Id));
        Assert.Null(store.Get(four.Item!.Id));
        Assert.Equal(2, store.Count);
        Assert.Equal(CaptureStatus.TooLong, store.Capture(new string('x', 100_001)).Status);
    }

    [Fact]
    public void MarkUsed_UpdatesRecencyAndProtectsFromAgeCleanup()
    {
        using var directory = new TestDirectory();
        var time = new ManualTimeProvider(Start);
        using var store = CreateStore(directory, time,
            new HistoryOptions { MaxHistoryItems = 10, RetentionDays = 1 });
        var first = store.Capture("first")!.Item!;
        time.Advance(TimeSpan.FromHours(20));
        var second = store.Capture("second")!.Item!;
        time.Advance(TimeSpan.FromHours(3));

        var used = store.MarkUsed(first.Id)!;
        store.Prune();

        Assert.Equal(1, used.UseCount);
        Assert.NotNull(store.Get(first.Id));
        Assert.NotNull(store.Get(second.Id));
        Assert.Equal(used.LastUsedAt, store.Search()[0].LastUsedAt);
    }

    [Fact]
    public void PinAndDeleteAndClearAll_ArePersisted()
    {
        using var directory = new TestDirectory();
        var time = new ManualTimeProvider(Start);
        var db = directory.File("history.db");
        var key = directory.File("db.key");
        using (var store = new EncryptedHistoryStore(db, key, null, time))
        {
            var first = store.Capture("first")!.Item!;
            var second = store.Capture("second")!.Item!;
            store.SetPinned(first.Id, true);
            Assert.True(store.Delete(second.Id));
            Assert.False(store.Delete(second.Id));
        }

        using (var reopened = new EncryptedHistoryStore(db, key, null, time))
        {
            Assert.Equal(1, reopened.Count);
            var item = Assert.Single(reopened.Search());
            Assert.Equal("first", item.Content);
            Assert.True(item.IsPinned);
            reopened.ClearAll();
            Assert.Equal(0, reopened.Count);
        }

        using (var afterClear = new EncryptedHistoryStore(db, key, null, time))
        {
            Assert.Equal(0, afterClear.Count);
        }
    }

    [Fact]
    public void Store_EncryptsDatabaseAndWalWithoutPlaintextLeaks()
    {
        using var directory = new TestDirectory();
        var time = new ManualTimeProvider(Start);
        var db = directory.File("history.db");
        var key = directory.File("db.key");
        const string secret = "ECHOCLIP-PLAINTEXT-MARKER-9fa55b7e-机密文本";
        using var store = new EncryptedHistoryStore(db, key, null, time);
        store.Capture(secret);
        store.Search();

        // The live database (and any WAL) must not contain the UTF-8 or UTF-16 text.
        foreach (var path in new[] { db, db + "-wal" })
        {
            if (!File.Exists(path))
            {
                continue;
            }

            var bytes = ReadAllBytesShared(path);
            Assert.Equal(-1, IndexOf(bytes, Encoding.UTF8.GetBytes("PLAINTEXT-MARKER")));
            Assert.Equal(-1, IndexOf(bytes, Encoding.UTF8.GetBytes(secret)));
            Assert.Equal(-1, IndexOf(bytes, Encoding.Unicode.GetBytes(secret)));
            Assert.True(bytes.Length > 0);
        }

        // A copy of the database without the protected key cannot be opened by SQLite.
        var copy = directory.File("copied.db");
        File.Copy(db, copy);
        using var hijack = new SqliteConnection($"Data Source={copy};Mode=ReadOnly;Pooling=False");
        hijack.Open();
        using var command = hijack.CreateCommand();
        command.CommandText = "SELECT count(*) FROM sqlite_master;";
        Assert.Throws<SqliteException>(() => command.ExecuteScalar());

        var protectedKey = File.ReadAllText(key);
        Assert.NotEmpty(protectedKey);
        Assert.DoesNotContain("history", protectedKey, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void WrongOrCorruptProtectedKey_IsRejectedWithoutDamagingDatabase()
    {
        using var directory = new TestDirectory();
        var time = new ManualTimeProvider(Start);
        var db = directory.File("history.db");
        var key = directory.File("db.key");
        using (var store = new EncryptedHistoryStore(db, key, null, time))
        {
            store.Capture("survives");
        }

        var originalKey = File.ReadAllText(key);
        var keyBytes = Convert.FromBase64String(originalKey);
        keyBytes[^1] ^= 0xFF;
        File.WriteAllText(key, Convert.ToBase64String(keyBytes));

        Assert.Throws<InvalidDataException>(() => new EncryptedHistoryStore(db, key, null, time));

        File.Delete(key);
        var newKey = new DatabaseKeyStore(key).GetOrCreateKey();
        Assert.Equal(32, newKey.Length);
        Assert.Throws<InvalidDataException>(() => new EncryptedHistoryStore(db, key, null, time));
    }

    [Fact]
    public void Search_AndUpdateOptions_WorkThroughStoreCache()
    {
        using var directory = new TestDirectory();
        var time = new ManualTimeProvider(Start);
        using var store = CreateStore(directory, time);
        store.Capture("部署 production 服务");
        store.Capture("部署 staging 服务");
        store.Capture("无关内容");

        Assert.Equal(2, store.Search("部署").Count);
        Assert.Single(store.Search("production"));
        Assert.Single(store.Search("production 部署"));

        var removed = store.UpdateOptions(new HistoryOptions { MaxHistoryItems = 1, RetentionDays = 90 });
        Assert.Equal(2, removed);
        Assert.Equal(1, store.Count);
    }

    [Fact]
    public void SearchModeOption_SwitchesBetweenFuzzyAndStrictAtRuntime()
    {
        using var directory = new TestDirectory();
        var time = new ManualTimeProvider(Start);
        using var store = CreateStore(directory, time);
        store.Capture("gcm configuration");
        store.Capture("git commit -m \"message\"");

        var fuzzyDefault = store.Search("gcm");
        Assert.Equal(2, fuzzyDefault.Count);
        Assert.Equal("gcm configuration", fuzzyDefault[0].Content);

        store.UpdateOptions(new HistoryOptions { SearchMode = SearchMode.Strict });
        var strict = Assert.Single(store.Search("gcm"));
        Assert.Equal("gcm configuration", strict.Content);

        store.UpdateOptions(new HistoryOptions { SearchMode = SearchMode.Fuzzy });
        Assert.Equal(2, store.Search("gcm").Count);
    }

    private static EncryptedHistoryStore CreateStore(
        TestDirectory directory,
        ManualTimeProvider time,
        HistoryOptions? options = null)
    {
        return new EncryptedHistoryStore(
            directory.File("history.db"),
            directory.File("db.key"),
            options,
            time);
    }

    private static byte[] ReadAllBytesShared(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var memory = new MemoryStream();
        stream.CopyTo(memory);
        return memory.ToArray();
    }

    private static int IndexOf(byte[] source, byte[] pattern)
    {
        if (pattern.Length == 0)
        {
            return 0;
        }

        return source.AsSpan().IndexOf(pattern);
    }
}
