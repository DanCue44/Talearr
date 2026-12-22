using System;
using System.Data;
using System.IO;
using Dapper;
using Microsoft.Data.Sqlite;
using NLog;
using NzbDrone.Common.EnvironmentInfo;
using NzbDrone.Common.Extensions;

namespace NzbDrone.Core.Talearr.Recordings
{
    public interface ITalearrDatabase
    {
        string DatabasePath { get; }
        int SchemaVersion { get; }

        // Opens a connection to talearr.db, creating or upgrading the file first if needed.
        IDbConnection OpenConnection();

        // Deletes the file and starts again. Everything in it is a rebuildable cache.
        void Reset(string reason);

        bool IsCorruption(Exception ex);
    }

    // Talearr: a small SQLite file next to chaptarr.db that only Talearr opens. It holds
    // rebuildable data (Audible facts, which edition resolved to which product, optional request
    // provenance) and per-book abridged overrides (safe to lose: the book then follows the global
    // grab policy), keyed by provider identity rather than Chaptarr row ids. Chaptarr never reads
    // it, it is not part of the FluentMigrator schema, and losing it only costs a refetch.
    //
    // Schema versions live in PRAGMA user_version. A file that is corrupt, unreadable or written
    // by a newer Talearr is moved aside and recreated rather than repaired.
    public class TalearrDatabase : ITalearrDatabase
    {
        public const string FileName = "talearr.db";

        private const int SqliteCorrupt = 11;
        private const int SqliteNotADatabase = 26;

        // One entry per schema version. Never edit a shipped entry; append a new one.
        private static readonly string[] Migrations =
        {
            // 1: Phase 2 recordings cache.
            @"
CREATE TABLE IF NOT EXISTS AudibleProducts (
    Marketplace    TEXT NOT NULL,
    Asin           TEXT NOT NULL,
    Status         INTEGER NOT NULL,
    Title          TEXT,
    Subtitle       TEXT,
    FormatType     TEXT,
    RuntimeMinutes INTEGER,
    Narrators      TEXT,
    Authors        TEXT,
    Publisher      TEXT,
    ReleaseDate    TEXT,
    Language       TEXT,
    Source         TEXT NOT NULL,
    FetchedAt      TEXT NOT NULL,
    PRIMARY KEY (Marketplace, Asin)
);

CREATE TABLE IF NOT EXISTS EditionAudibleLinks (
    ForeignEditionId TEXT NOT NULL,
    Marketplace      TEXT NOT NULL,
    Asin             TEXT,
    Method           TEXT NOT NULL,
    Confidence       REAL NOT NULL,
    EditionIdHint    INTEGER,
    CheckedAt        TEXT NOT NULL,
    PRIMARY KEY (ForeignEditionId, Marketplace)
);

CREATE INDEX IF NOT EXISTS IX_EditionAudibleLinks_Asin ON EditionAudibleLinks (Marketplace, Asin);

CREATE TABLE IF NOT EXISTS RecordingRequests (
    Id               INTEGER PRIMARY KEY,
    BaseBookId       TEXT NOT NULL,
    CopyBookIdHint   INTEGER,
    ForeignEditionId TEXT,
    Kind             TEXT NOT NULL,
    RequestedBy      TEXT,
    ExternalRef      TEXT,
    CreatedAt        TEXT NOT NULL
);

CREATE INDEX IF NOT EXISTS IX_RecordingRequests_BaseBookId ON RecordingRequests (BaseBookId);
",

            // 2: Audiobookshelf library awareness (Talearr/Audiobookshelf). Rows are keyed by the
            // connection (Notifications row id) and the ABS library item id; a sync replaces them.
            @"
CREATE TABLE IF NOT EXISTS AbsItems (
    ConnectionId    INTEGER NOT NULL,
    ItemId          TEXT NOT NULL,
    LibraryId       TEXT NOT NULL,
    Path            TEXT,
    LocalPath       TEXT,
    Title           TEXT,
    Subtitle        TEXT,
    Authors         TEXT,
    Narrators       TEXT,
    Asin            TEXT,
    Isbn            TEXT,
    DurationSeconds REAL,
    Abridged        INTEGER NOT NULL DEFAULT 0,
    HasAudio        INTEGER NOT NULL DEFAULT 0,
    HasEbook        INTEGER NOT NULL DEFAULT 0,
    EbookFormat     TEXT,
    UpdatedAt       TEXT,
    SyncedAt        TEXT NOT NULL,
    PRIMARY KEY (ConnectionId, ItemId)
);

CREATE TABLE IF NOT EXISTS AbsItemBooks (
    ConnectionId INTEGER NOT NULL,
    ItemId       TEXT NOT NULL,
    BookId       INTEGER NOT NULL,
    Method       TEXT NOT NULL,
    Managed      INTEGER NOT NULL DEFAULT 0,
    PRIMARY KEY (ConnectionId, ItemId, BookId)
);

CREATE INDEX IF NOT EXISTS IX_AbsItemBooks_BookId ON AbsItemBooks (BookId);

CREATE TABLE IF NOT EXISTS AbsSyncState (
    ConnectionId INTEGER PRIMARY KEY,
    LastSyncAt   TEXT,
    LastError    TEXT,
    ItemCount    INTEGER NOT NULL DEFAULT 0,
    MatchedCount INTEGER NOT NULL DEFAULT 0
);
",

            // 3: per-book abridged policy overrides (Talearr/GrabPolicy/TalearrBookGrabPolicyStore).
            // Keyed by the work (the audiobook row's provider BaseBookId, the key recordings use),
            // so an override survives refresh and row churn. Losing a row only means the book
            // follows the global grab policy again.
            @"
CREATE TABLE IF NOT EXISTS BookGrabPolicies (
    WorkKey          TEXT NOT NULL PRIMARY KEY COLLATE NOCASE,
    AbridgedPolicy   TEXT NOT NULL,
    BookIdHint       INTEGER,
    ForeignEditionId TEXT,
    Title            TEXT,
    UpdatedAt        TEXT NOT NULL
);
",

            // 4: book tags (Talearr/Tags/TalearrBookTagStore). Chaptarr only tags authors; these
            // rows tag single book rows with ids from Chaptarr's own Tags table. Losing a row only
            // drops that tag from the book.
            @"
CREATE TABLE IF NOT EXISTS BookTags (
    BookId INTEGER NOT NULL,
    TagId  INTEGER NOT NULL,
    PRIMARY KEY (BookId, TagId)
);

CREATE INDEX IF NOT EXISTS IX_BookTags_TagId ON BookTags (TagId);
",

            // 5: merge redirects (Talearr/Catalog/TalearrMergeRedirectStore). Provider ids of rows
            // removed by the merge tool, pointing at the row they were merged into, so a refresh or
            // an add that still sees the old id updates the kept row instead of adding it again.
            // MediaType is -1 for authors. Losing a row only means a merged duplicate can come back.
            @"
CREATE TABLE IF NOT EXISTS MergeRedirects (
    EntityType TEXT NOT NULL,
    MediaType  INTEGER NOT NULL,
    ProviderId TEXT NOT NULL COLLATE NOCASE,
    TargetId   INTEGER NOT NULL,
    SourceId   INTEGER,
    Title      TEXT,
    CreatedAt  TEXT NOT NULL,
    PRIMARY KEY (EntityType, MediaType, ProviderId)
);

CREATE INDEX IF NOT EXISTS IX_MergeRedirects_Target ON MergeRedirects (EntityType, TargetId);
",

            // 6: upgrade cooldowns (Talearr/QualityLadder/TalearrUpgradeCooldown). A book whose
            // upgrade download was rejected at import by the upgrade guard is not upgraded again
            // automatically until Until. Losing a row only ends that pause early.
            @"
CREATE TABLE IF NOT EXISTS UpgradeCooldowns (
    BookId       INTEGER NOT NULL PRIMARY KEY,
    Until        TEXT NOT NULL,
    Reason       TEXT,
    DownloadId   TEXT,
    ReleaseTitle TEXT,
    CreatedAt    TEXT NOT NULL
);
",

            // 7: MAM bonus points auto-spend log (Indexers/MyAnonaMouse/MyAnonaMouseBonusPurchaseStore).
            // Every purchase attempt and dry run. It drives the daily cap and the back-off, so
            // losing it only resets those (MAM itself still refuses unaffordable purchases).
            @"
CREATE TABLE IF NOT EXISTS MamBonusPurchases (
    Id            INTEGER PRIMARY KEY,
    IndexerId     INTEGER NOT NULL,
    AttemptedAt   TEXT NOT NULL,
    SpendType     TEXT NOT NULL,
    Parameters    TEXT,
    EstimatedCost INTEGER NOT NULL DEFAULT 0,
    PointsBefore  REAL,
    DryRun        INTEGER NOT NULL DEFAULT 0,
    Success       INTEGER NOT NULL DEFAULT 0,
    Message       TEXT,
    Response      TEXT,
    Reason        TEXT
);

CREATE INDEX IF NOT EXISTS IX_MamBonusPurchases_Indexer ON MamBonusPurchases (IndexerId, AttemptedAt);
",

            // 8: MAM freeleech seeding filler (Talearr/MamFiller/TalearrMamFillerStore). Torrents the
            // filler sent to the client, keyed by MAM torrent id (dedupe), plus its run state
            // (last run, back-off, preview). Losing it only means the filler may skip its
            // interval once and forgets which client torrents it added.
            @"
CREATE TABLE IF NOT EXISTS TalearrFillerTorrents (
    TorrentId      TEXT NOT NULL PRIMARY KEY,
    Title          TEXT,
    Size           INTEGER NOT NULL DEFAULT 0,
    IsAudiobook    INTEGER NOT NULL DEFAULT 0,
    AddedAt        TEXT NOT NULL,
    ClientHash     TEXT,
    DownloadClient TEXT,
    Category       TEXT,
    State          TEXT NOT NULL,
    UpdatedAt      TEXT
);

CREATE INDEX IF NOT EXISTS IX_TalearrFillerTorrents_ClientHash ON TalearrFillerTorrents (ClientHash);

CREATE TABLE IF NOT EXISTS TalearrFillerState (
    Key   TEXT NOT NULL PRIMARY KEY,
    Value TEXT
);
",

            // 9: reader hand-off deliveries (Talearr/ReaderHandoff/TalearrReaderHandoffStore), one
            // row per library file, so a replayed import does not send the same ebook twice and a
            // failed copy can be retried. Losing it only means a replay may copy a book again.
            @"
CREATE TABLE IF NOT EXISTS ReaderHandoffDeliveries (
    BookFileId    INTEGER NOT NULL PRIMARY KEY,
    BookId        INTEGER NOT NULL,
    SourcePath    TEXT NOT NULL,
    SourceSize    INTEGER NOT NULL DEFAULT 0,
    DeliveredPath TEXT,
    State         TEXT NOT NULL,
    Attempts      INTEGER NOT NULL DEFAULT 0,
    LastError     TEXT,
    UpdatedAt     TEXT NOT NULL
);

CREATE INDEX IF NOT EXISTS IX_ReaderHandoffDeliveries_State ON ReaderHandoffDeliveries (State);
",

            // 10: decision explanations (Talearr/Explain/TalearrDecisionStore). Why a search grabbed
            // or skipped releases and why an import finished or stopped, the most recent entries per
            // book only. Losing it only empties the "Why" tab until the next search or import.
            @"
CREATE TABLE IF NOT EXISTS BookDecisions (
    Id           INTEGER PRIMARY KEY,
    BookId       INTEGER NOT NULL,
    Stage        TEXT NOT NULL,
    Outcome      TEXT NOT NULL,
    Code         TEXT NOT NULL,
    Summary      TEXT NOT NULL,
    Details      TEXT,
    ReleaseTitle TEXT,
    DownloadId   TEXT,
    CreatedAt    TEXT NOT NULL
);

CREATE INDEX IF NOT EXISTS IX_BookDecisions_BookId ON BookDecisions (BookId, CreatedAt);
",

            // 11: book detail edits (Talearr/BookEdits/TalearrBookEditStore). The title and series a
            // user set for a work (keyed like BookGrabPolicies), narrators set for an edition (keyed
            // by TalearrEditionKey), and the Series rows Talearr created for those edits. Each edit
            // row also keeps the provider's values so clearing it can put them back. Losing it means
            // the next refresh brings the provider's details back.
            @"
CREATE TABLE IF NOT EXISTS BookDetailEdits (
    WorkKey    TEXT NOT NULL PRIMARY KEY COLLATE NOCASE,
    Title      TEXT,
    Series     TEXT,
    Provider   TEXT,
    BookIdHint INTEGER,
    UpdatedAt  TEXT NOT NULL
);

CREATE TABLE IF NOT EXISTS NarratorEdits (
    EditionKey TEXT NOT NULL PRIMARY KEY COLLATE NOCASE,
    WorkKey    TEXT NOT NULL COLLATE NOCASE,
    Narrators  TEXT NOT NULL,
    Provider   TEXT,
    BookIdHint INTEGER,
    UpdatedAt  TEXT NOT NULL
);

CREATE INDEX IF NOT EXISTS IX_NarratorEdits_WorkKey ON NarratorEdits (WorkKey);

CREATE TABLE IF NOT EXISTS UserSeries (
    SeriesId  INTEGER NOT NULL PRIMARY KEY,
    AuthorId  INTEGER NOT NULL,
    MediaType INTEGER NOT NULL,
    Title     TEXT NOT NULL,
    CreatedAt TEXT NOT NULL
);
",

            // 12: the last Audible catalog read for each author (Audible fill of the metadata
            // source). Kept so an Audible outage does not drop the books it filled in; losing it
            // only costs a refetch.
            @"
CREATE TABLE IF NOT EXISTS AudibleAuthorCatalogs (
    AuthorKey   TEXT NOT NULL COLLATE NOCASE,
    Marketplace TEXT NOT NULL COLLATE NOCASE,
    Items       TEXT NOT NULL,
    FetchedAt   TEXT NOT NULL,
    PRIMARY KEY (AuthorKey, Marketplace)
);
",

            // 13: when each import list exclusion was added (Talearr/ImportListExclusions). Keyed by
            // provider id and media scope ("hc:123|all"); the shared table has no date column.
            // Losing it only blanks the dates.
            @"
CREATE TABLE IF NOT EXISTS ImportListExclusionDates (
    ExclusionKey TEXT NOT NULL PRIMARY KEY COLLATE NOCASE,
    AddedAt      TEXT NOT NULL
);
",

            // 14: the series a user picked as a work's main one when it is in more than one
            // (Talearr/PreferredSeries). Keyed like BookDetailEdits; the series is kept by title,
            // so the audiobook and ebook rows share it. Provider keeps each row's own main series
            // so clearing the choice puts it back. Losing it means the provider's first series is
            // the main one again after the next refresh.
            @"
CREATE TABLE IF NOT EXISTS PreferredSeries (
    WorkKey     TEXT NOT NULL PRIMARY KEY COLLATE NOCASE,
    SeriesTitle TEXT NOT NULL,
    Provider    TEXT,
    BookIdHint  INTEGER,
    UpdatedAt   TEXT NOT NULL
);
",

            // 15: books whose edition the user locked (Talearr/EditionLocks). Keyed by book row id
            // with the edition's provider key, so a refresh that recreates the edition row still
            // finds it. Losing it unlocks the books; their edition stays as it was.
            @"
CREATE TABLE IF NOT EXISTS EditionLocks (
    BookId        INTEGER NOT NULL PRIMARY KEY,
    EditionKey    TEXT,
    EditionIdHint INTEGER,
    LockedAt      TEXT NOT NULL
);
",

            // 16: the title a user set for a work in Edit book (Talearr/Titles). Keyed like
            // BookDetailEdits, so the audiobook and ebook rows share it. Only what Talearr shows
            // and names files with; the Books row keeps the metadata title, which searches try first.
            // Losing it shows the metadata title again.
            @"
CREATE TABLE IF NOT EXISTS TitleOverrides (
    WorkKey    TEXT NOT NULL PRIMARY KEY COLLATE NOCASE,
    Title      TEXT NOT NULL,
    BookIdHint INTEGER,
    UpdatedAt  TEXT NOT NULL
);
",

            // 17: series a user removed from an author page (Talearr/RemovedSeries). ProviderIds
            // holds the series' ids ("hc:1 az:B0X"), so a refresh that lists it under any of them
            // leaves it out. Losing it brings the series back on the next refresh.
            @"
CREATE TABLE IF NOT EXISTS RemovedSeries (
    Id          INTEGER NOT NULL PRIMARY KEY,
    AuthorId    INTEGER NOT NULL,
    Title       TEXT NOT NULL,
    ProviderIds TEXT NOT NULL,
    RemovedAt   TEXT NOT NULL
);
",

            // 18: reader folders are Connect entries, one row per library file and folder. Target is
            // the connection id (0 = the old Reader hand-off setting until it moves to Connect).
            @"
CREATE TABLE ReaderHandoffDeliveries_new (
    BookFileId    INTEGER NOT NULL,
    Target        INTEGER NOT NULL DEFAULT 0,
    BookId        INTEGER NOT NULL,
    SourcePath    TEXT NOT NULL,
    SourceSize    INTEGER NOT NULL DEFAULT 0,
    DeliveredPath TEXT,
    State         TEXT NOT NULL,
    Attempts      INTEGER NOT NULL DEFAULT 0,
    LastError     TEXT,
    UpdatedAt     TEXT NOT NULL,
    PRIMARY KEY (BookFileId, Target)
);

INSERT INTO ReaderHandoffDeliveries_new (BookFileId, Target, BookId, SourcePath, SourceSize, DeliveredPath, State, Attempts, LastError, UpdatedAt)
SELECT BookFileId, 0, BookId, SourcePath, SourceSize, DeliveredPath, State, Attempts, LastError, UpdatedAt FROM ReaderHandoffDeliveries;

DROP TABLE ReaderHandoffDeliveries;
ALTER TABLE ReaderHandoffDeliveries_new RENAME TO ReaderHandoffDeliveries;
CREATE INDEX IF NOT EXISTS IX_ReaderHandoffDeliveries_State ON ReaderHandoffDeliveries (State);
",

            // 19: the cover a user picked for a book (Talearr/Covers), by book row id, so the
            // audiobook and the ebook have their own. Losing it shows the edition's cover again.
            @"
CREATE TABLE IF NOT EXISTS CoverChoices (
    BookId    INTEGER NOT NULL PRIMARY KEY,
    Url       TEXT NOT NULL,
    UpdatedAt TEXT NOT NULL
);
"
        };

        public static int CurrentSchemaVersion => Migrations.Length;

        private readonly Logger _logger;
        private readonly object _lock = new object();
        private readonly string _connectionString;
        private bool _initialized;

        public TalearrDatabase(IAppFolderInfo appFolderInfo, Logger logger)
        {
            _logger = logger;

            // Next to chaptarr.db, wherever the app data folder is.
            var folder = Path.GetDirectoryName(appFolderInfo.GetDatabase());
            if (string.IsNullOrWhiteSpace(folder))
            {
                folder = appFolderInfo.AppDataFolder;
            }

            DatabasePath = Path.Combine(folder, FileName);
            _connectionString = new SqliteConnectionStringBuilder
            {
                DataSource = DatabasePath,
                Mode = SqliteOpenMode.ReadWriteCreate,
                Cache = SqliteCacheMode.Private,

                // No pooling, so Reset can always delete the file. Volumes here are tiny.
                Pooling = false
            }.ToString();
        }

        public string DatabasePath { get; }

        public int SchemaVersion
        {
            get
            {
                using var connection = OpenConnection();
                return connection.ExecuteScalar<int>("PRAGMA user_version;");
            }
        }

        public IDbConnection OpenConnection()
        {
            EnsureInitialized();
            return OpenRaw();
        }

        public void Reset(string reason)
        {
            lock (_lock)
            {
                _logger.Warn("Talearr: recreating {0} ({1}). It holds cached data (Audible facts, the Audiobookshelf library), which is fetched again, per-book abridged overrides, which fall back to the global grab policy, book tags and book detail edits, which the next refresh replaces with the provider's details.", FileName, reason);
                MoveAside();
                _initialized = false;
                InitializeCore(allowRecreate: false);
            }
        }

        public bool IsCorruption(Exception ex)
        {
            for (var current = ex; current != null; current = current.InnerException)
            {
                if (current is SqliteException sqlite &&
                    (sqlite.SqliteErrorCode == SqliteCorrupt || sqlite.SqliteErrorCode == SqliteNotADatabase))
                {
                    return true;
                }
            }

            return false;
        }

        private void EnsureInitialized()
        {
            if (_initialized && File.Exists(DatabasePath))
            {
                return;
            }

            lock (_lock)
            {
                if (_initialized && File.Exists(DatabasePath))
                {
                    return;
                }

                InitializeCore(allowRecreate: true);
            }
        }

        private void InitializeCore(bool allowRecreate)
        {
            try
            {
                using var connection = OpenRaw();

                var check = connection.ExecuteScalar<string>("PRAGMA quick_check(1);");
                if (!string.Equals(check, "ok", StringComparison.OrdinalIgnoreCase))
                {
                    throw new TalearrDatabaseUnusableException($"integrity check returned '{check}'");
                }

                var version = connection.ExecuteScalar<int>("PRAGMA user_version;");
                if (version > CurrentSchemaVersion)
                {
                    throw new TalearrDatabaseUnusableException($"schema version {version} is newer than this Talearr ({CurrentSchemaVersion})");
                }

                for (var next = version; next < CurrentSchemaVersion; next++)
                {
                    using var transaction = connection.BeginTransaction();
                    connection.Execute(Migrations[next], transaction: transaction);
                    connection.Execute($"PRAGMA user_version = {next + 1};", transaction: transaction);
                    transaction.Commit();

                    _logger.Debug("Talearr: {0} schema upgraded to version {1}", FileName, next + 1);
                }

                _initialized = true;
            }
            catch (Exception ex) when (allowRecreate && (ex is TalearrDatabaseUnusableException || IsCorruption(ex)))
            {
                _logger.Warn("Talearr: {0} is unusable ({1}); recreating it. It holds cached data (Audible facts, the Audiobookshelf library), per-book abridged overrides (books fall back to the global grab policy), book tags and book detail edits.", FileName, ex.Message);
                MoveAside();
                InitializeCore(allowRecreate: false);
            }
        }

        private SqliteConnection OpenRaw()
        {
            var connection = new SqliteConnection(_connectionString);
            connection.Open();

            using (var command = connection.CreateCommand())
            {
                command.CommandText = "PRAGMA journal_mode=WAL; PRAGMA synchronous=NORMAL; PRAGMA busy_timeout=3000;";
                command.ExecuteNonQuery();
            }

            return connection;
        }

        private void MoveAside()
        {
            SqliteConnection.ClearAllPools();

            try
            {
                if (File.Exists(DatabasePath))
                {
                    var aside = DatabasePath + ".broken";
                    if (File.Exists(aside))
                    {
                        File.Delete(aside);
                    }

                    File.Move(DatabasePath, aside);
                }
            }
            catch (Exception ex)
            {
                _logger.Debug(ex, "Talearr: could not move {0} aside, deleting it", FileName);
                TryDelete(DatabasePath);
            }

            TryDelete(DatabasePath + "-wal");
            TryDelete(DatabasePath + "-shm");
        }

        private void TryDelete(string path)
        {
            try
            {
                if (File.Exists(path))
                {
                    File.Delete(path);
                }
            }
            catch (Exception ex)
            {
                _logger.Debug(ex, "Talearr: could not delete {0}", path);
            }
        }
    }

    public class TalearrDatabaseUnusableException : Exception
    {
        public TalearrDatabaseUnusableException(string message)
            : base(message)
        {
        }
    }
}
