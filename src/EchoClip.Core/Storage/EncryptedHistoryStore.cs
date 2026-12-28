using System.Security.Cryptography;
using System.Text;
using EchoClip.Core.Models;
using EchoClip.Core.Search;
using Microsoft.Data.Sqlite;
using SQLitePCL;

namespace EchoClip.Core.Storage;

/// <summary>
/// Thread-safe clipboard history backed by a SQLCipher-encrypted SQLite database.
/// All decrypted state is limited to process memory; no plaintext index is written to disk.
/// </summary>
public sealed class EncryptedHistoryStore : IDisposable
{
    private const int SchemaVersion = 1;
    private readonly object _gate = new();
    private readonly SqliteConnection _connection;
    private readonly TimeProvider _timeProvider;
    private readonly Dictionary<long, ClipboardItem> _byId = new();
    private readonly Dictionary<string, ClipboardItem> _byHash = new(StringComparer.Ordinal);
    private readonly Dictionary<long, string> _hashById = new();
    private readonly Dictionary<long, SearchDocument> _documents = new();
    private HistoryOptions _options;
    private bool _disposed;

    public EncryptedHistoryStore(
        string databasePath,
        string keyFilePath,
        HistoryOptions? options = null,
        TimeProvider? timeProvider = null)
    {
        DatabasePath = Path.GetFullPath(databasePath);
        _options = ValidateOptions(options ?? new HistoryOptions());
        _timeProvider = timeProvider ?? TimeProvider.System;

        Directory.CreateDirectory(Path.GetDirectoryName(DatabasePath)
            ?? throw new InvalidOperationException("无法确定数据库目录。"));

        Batteries_V2.Init();
        var keyStore = new DatabaseKeyStore(keyFilePath);
        var key = keyStore.GetOrCreateKey();
        try
        {
            var connectionString = new SqliteConnectionStringBuilder
            {
                DataSource = DatabasePath,
                Mode = SqliteOpenMode.ReadWriteCreate,
                Cache = SqliteCacheMode.Private,
                Pooling = false,
                ForeignKeys = true,
            }.ToString();

            _connection = new SqliteConnection(connectionString);
            _connection.Open();
            try
            {
                ConfigureEncryptedConnection(key);
                LoadCache();
                PruneLocked();
            }
            catch
            {
                _connection.Dispose();
                throw;
            }
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
        }
    }

    public string DatabasePath { get; }

    public HistoryOptions Options
    {
        get
        {
            lock (_gate)
            {
                ThrowIfDisposed();
                return _options;
            }
        }
    }

    public int Count
    {
        get
        {
            lock (_gate)
            {
                ThrowIfDisposed();
                return _byId.Count;
            }
        }
    }

    public CaptureResult Capture(string? text)
    {
        lock (_gate)
        {
            ThrowIfDisposed();
            if (string.IsNullOrWhiteSpace(text))
            {
                return new CaptureResult(CaptureStatus.Ignored, null);
            }

            if (text.Length > _options.MaxTextLength)
            {
                return new CaptureResult(CaptureStatus.TooLong, null);
            }

            var now = NowMilliseconds();
            var hash = ComputeHash(text);
            if (_byHash.TryGetValue(hash, out var existing))
            {
                using var update = _connection.CreateCommand();
                update.CommandText =
                    "UPDATE clipboard_items SET last_copied_at = $now, copy_count = copy_count + 1 WHERE id = $id;";
                update.Parameters.AddWithValue("$now", now);
                update.Parameters.AddWithValue("$id", existing.Id);
                update.ExecuteNonQuery();

                var copiedAt = FromMilliseconds(now);
                var updated = existing with
                {
                    LastCopiedAt = copiedAt,
                    CopyCount = existing.CopyCount + 1,
                };
                Cache(updated, hash);
                PruneLocked();
                return new CaptureResult(CaptureStatus.Duplicate, updated);
            }

            using var insert = _connection.CreateCommand();
            insert.CommandText =
                """
                INSERT INTO clipboard_items
                    (content, content_hash, created_at, last_copied_at, last_used_at,
                     copy_count, use_count, pinned, pinned_at, char_count)
                VALUES
                    ($content, $hash, $created, $copied, NULL, 1, 0, 0, NULL, $length);
                SELECT last_insert_rowid();
                """;
            insert.Parameters.AddWithValue("$content", text);
            insert.Parameters.AddWithValue("$hash", hash);
            insert.Parameters.AddWithValue("$created", now);
            insert.Parameters.AddWithValue("$copied", now);
            insert.Parameters.AddWithValue("$length", text.Length);
            var id = (long)(insert.ExecuteScalar()
                ?? throw new InvalidOperationException("插入剪贴板记录后未取得记录编号。"));

            var timestamp = FromMilliseconds(now);
            var item = new ClipboardItem
            {
                Id = id,
                Content = text,
                CreatedAt = timestamp,
                LastCopiedAt = timestamp,
                CopyCount = 1,
                UseCount = 0,
                IsPinned = false,
            };
            Cache(item, hash);
            PruneLocked();
            return new CaptureResult(CaptureStatus.Added, item);
        }
    }

    /// <summary>Returns all rows in display order for the given query.</summary>
    public IReadOnlyList<ClipboardItem> Search(string? query = null)
    {
        lock (_gate)
        {
            ThrowIfDisposed();
            return ClipboardSearcher.SearchDocuments(
                _documents.Values,
                query,
                _timeProvider.GetUtcNow(),
                _options.SearchMode);
        }
    }

    public ClipboardItem? Get(long id)
    {
        lock (_gate)
        {
            ThrowIfDisposed();
            return _byId.GetValueOrDefault(id);
        }
    }

    public ClipboardItem? MarkUsed(long id)
    {
        lock (_gate)
        {
            ThrowIfDisposed();
            if (!_byId.TryGetValue(id, out var existing))
            {
                return null;
            }

            var now = NowMilliseconds();
            using var update = _connection.CreateCommand();
            update.CommandText =
                "UPDATE clipboard_items SET last_used_at = $now, use_count = use_count + 1 WHERE id = $id;";
            update.Parameters.AddWithValue("$now", now);
            update.Parameters.AddWithValue("$id", id);
            update.ExecuteNonQuery();

            var updated = existing with
            {
                LastUsedAt = FromMilliseconds(now),
                UseCount = existing.UseCount + 1,
            };
            Cache(updated, _hashById[id]);
            return updated;
        }
    }

    public ClipboardItem? SetPinned(long id, bool pinned)
    {
        lock (_gate)
        {
            ThrowIfDisposed();
            if (!_byId.TryGetValue(id, out var existing))
            {
                return null;
            }

            var now = NowMilliseconds();
            using var update = _connection.CreateCommand();
            update.CommandText =
                "UPDATE clipboard_items SET pinned = $pinned, pinned_at = $pinnedAt WHERE id = $id;";
            update.Parameters.AddWithValue("$pinned", pinned ? 1 : 0);
            update.Parameters.AddWithValue("$pinnedAt", pinned ? now : DBNull.Value);
            update.Parameters.AddWithValue("$id", id);
            update.ExecuteNonQuery();

            var updated = existing with { IsPinned = pinned };
            Cache(updated, _hashById[id]);
            return updated;
        }
    }

    public bool Delete(long id)
    {
        lock (_gate)
        {
            ThrowIfDisposed();
            using var delete = _connection.CreateCommand();
            delete.CommandText = "DELETE FROM clipboard_items WHERE id = $id;";
            delete.Parameters.AddWithValue("$id", id);
            if (delete.ExecuteNonQuery() == 0)
            {
                return false;
            }

            var hash = _hashById[id];
            _byId.Remove(id);
            _documents.Remove(id);
            _hashById.Remove(id);
            _byHash.Remove(hash);
            return true;
        }
    }

    /// <summary>
    /// Deletes every record, truncates the WAL and compacts the database. secure_delete
    /// overwrites freed pages before VACUUM removes them from the encrypted database file.
    /// </summary>
    public void ClearAll()
    {
        lock (_gate)
        {
            ThrowIfDisposed();
            using (var delete = _connection.CreateCommand())
            {
                delete.CommandText =
                    """
                    DELETE FROM clipboard_items;
                    DELETE FROM sqlite_sequence WHERE name = 'clipboard_items';
                    """;
                delete.ExecuteNonQuery();
            }

            _byId.Clear();
            _byHash.Clear();
            _hashById.Clear();
            _documents.Clear();

            using var maintenance = _connection.CreateCommand();
            maintenance.CommandText = "PRAGMA wal_checkpoint(TRUNCATE); VACUUM;";
            maintenance.ExecuteNonQuery();
        }
    }

    /// <summary>Applies new retention settings and immediately prunes expired records.</summary>
    public int UpdateOptions(HistoryOptions options)
    {
        lock (_gate)
        {
            ThrowIfDisposed();
            _options = ValidateOptions(options);
            return PruneLocked();
        }
    }

    public int Prune()
    {
        lock (_gate)
        {
            ThrowIfDisposed();
            return PruneLocked();
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _connection.Dispose();
            _byId.Clear();
            _byHash.Clear();
            _hashById.Clear();
            _documents.Clear();
        }
    }

    private void ConfigureEncryptedConnection(byte[] key)
    {
        var keyHex = Convert.ToHexString(key);
        using (var keyCommand = _connection.CreateCommand())
        {
            // SQLCipher raw-key syntax: x'<64 hex characters>'. The key is random, never user input.
            keyCommand.CommandText = $"PRAGMA key = \"x'{keyHex}'\";";
            keyCommand.ExecuteNonQuery();
        }

        string? cipherVersion;
        try
        {
            using var versionCommand = _connection.CreateCommand();
            versionCommand.CommandText = "PRAGMA cipher_version;";
            cipherVersion = versionCommand.ExecuteScalar() as string;
        }
        catch (SqliteException ex)
        {
            throw new InvalidDataException("历史数据库无法解密，或密钥文件与数据库不匹配。", ex);
        }

        if (string.IsNullOrWhiteSpace(cipherVersion))
        {
            throw new InvalidOperationException("当前 SQLite 提供程序未启用 SQLCipher 加密。");
        }

        // Opening sqlite_master forces SQLCipher to verify the key before any schema work.
        try
        {
            using var validate = _connection.CreateCommand();
            validate.CommandText = "SELECT count(*) FROM sqlite_master;";
            validate.ExecuteScalar();
        }
        catch (SqliteException ex)
        {
            throw new InvalidDataException("历史数据库无法解密，或密钥文件与数据库不匹配。", ex);
        }

        using var pragmas = _connection.CreateCommand();
        pragmas.CommandText =
            """
            PRAGMA foreign_keys = ON;
            PRAGMA secure_delete = ON;
            PRAGMA busy_timeout = 3000;
            PRAGMA journal_mode = WAL;
            PRAGMA synchronous = NORMAL;
            """;
        pragmas.ExecuteNonQuery();

        using var schema = _connection.CreateCommand();
        schema.CommandText =
            """
            CREATE TABLE IF NOT EXISTS clipboard_items (
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                content TEXT NOT NULL,
                content_hash TEXT NOT NULL UNIQUE,
                created_at INTEGER NOT NULL,
                last_copied_at INTEGER NOT NULL,
                last_used_at INTEGER NULL,
                copy_count INTEGER NOT NULL DEFAULT 1,
                use_count INTEGER NOT NULL DEFAULT 0,
                pinned INTEGER NOT NULL DEFAULT 0 CHECK (pinned IN (0, 1)),
                pinned_at INTEGER NULL,
                char_count INTEGER NOT NULL
            );
            CREATE INDEX IF NOT EXISTS ix_clipboard_items_pinned_recent
                ON clipboard_items (pinned DESC, last_copied_at DESC);
            PRAGMA user_version = 1;
            """;
        schema.ExecuteNonQuery();
    }

    private void LoadCache()
    {
        using var select = _connection.CreateCommand();
        select.CommandText =
            """
            SELECT id, content, content_hash, created_at, last_copied_at, last_used_at,
                   copy_count, use_count, pinned
            FROM clipboard_items;
            """;
        using var reader = select.ExecuteReader();
        while (reader.Read())
        {
            var item = new ClipboardItem
            {
                Id = reader.GetInt64(0),
                Content = reader.GetString(1),
                CreatedAt = FromMilliseconds(reader.GetInt64(3)),
                LastCopiedAt = FromMilliseconds(reader.GetInt64(4)),
                LastUsedAt = reader.IsDBNull(5) ? null : FromMilliseconds(reader.GetInt64(5)),
                CopyCount = reader.GetInt32(6),
                UseCount = reader.GetInt32(7),
                IsPinned = reader.GetInt64(8) != 0,
            };
            Cache(item, reader.GetString(2));
        }
    }

    private void Cache(ClipboardItem item, string hash)
    {
        _byId[item.Id] = item;
        _byHash[hash] = item;
        _hashById[item.Id] = hash;
        _documents[item.Id] = SearchDocument.Create(item);
    }

    private int PruneLocked()
    {
        var now = NowMilliseconds();
        var cutoff = _options.RetentionDays > 0
            ? now - _options.RetentionDays * 24L * 60L * 60L * 1000L
            : long.MinValue;

        var removeIds = new List<long>();
        var unpinned = _byId.Values
            .Where(item => !item.IsPinned)
            .OrderByDescending(item => item.LastActiveAt.ToUnixTimeMilliseconds())
            .ThenByDescending(item => item.Id)
            .ToArray();

        for (var index = 0; index < unpinned.Length; index++)
        {
            var item = unpinned[index];
            if (index >= _options.MaxHistoryItems || item.LastActiveAt.ToUnixTimeMilliseconds() < cutoff)
            {
                removeIds.Add(item.Id);
            }
        }

        if (removeIds.Count == 0)
        {
            return 0;
        }

        using var transaction = _connection.BeginTransaction();
        using (var delete = _connection.CreateCommand())
        {
            delete.Transaction = transaction;
            delete.CommandText = "DELETE FROM clipboard_items WHERE id = $id AND pinned = 0;";
            var idParameter = delete.Parameters.Add("$id", SqliteType.Integer);
            foreach (var id in removeIds)
            {
                idParameter.Value = id;
                delete.ExecuteNonQuery();
            }
        }

        transaction.Commit();
        foreach (var id in removeIds)
        {
            if (!_byId.Remove(id) || !_hashById.Remove(id, out var hash))
            {
                continue;
            }

            _byHash.Remove(hash);
            _documents.Remove(id);
        }

        return removeIds.Count;
    }

    private long NowMilliseconds() => _timeProvider.GetUtcNow().ToUnixTimeMilliseconds();

    private static DateTimeOffset FromMilliseconds(long milliseconds) =>
        DateTimeOffset.FromUnixTimeMilliseconds(milliseconds);

    private static string ComputeHash(string text)
    {
        var normalizedLineEndings = text.Replace("\r\n", "\n", StringComparison.Ordinal)
            .Replace('\r', '\n');
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(normalizedLineEndings)));
    }

    private static HistoryOptions ValidateOptions(HistoryOptions options)
    {
        if (options.MaxHistoryItems is < 1 or > 100_000)
        {
            throw new ArgumentOutOfRangeException(nameof(options), "MaxHistoryItems 必须在 1 到 100000 之间。");
        }

        if (options.RetentionDays is < 0 or > 3650)
        {
            throw new ArgumentOutOfRangeException(nameof(options), "RetentionDays 必须在 0 到 3650 之间。");
        }

        if (options.MaxTextLength is < 1 or > 5_000_000)
        {
            throw new ArgumentOutOfRangeException(nameof(options), "MaxTextLength 必须在 1 到 5000000 之间。");
        }

        return options;
    }

    private void ThrowIfDisposed()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
    }
}
