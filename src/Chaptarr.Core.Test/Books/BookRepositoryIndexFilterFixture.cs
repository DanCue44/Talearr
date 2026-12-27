using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Dapper;
using Microsoft.Data.Sqlite;
using NUnit.Framework;
using NzbDrone.Common.Messaging;
using NzbDrone.Core.Books;
using NzbDrone.Core.Datastore;
using NzbDrone.Core.Messaging.Events;
using NzbDrone.Core.Profiles.Qualities;
using NzbDrone.Core.Qualities;

namespace Chaptarr.Core.Test.Books
{
    [TestFixture]
    public class BookRepositoryIndexFilterFixture
    {
        private sealed class StubEventAggregator : IEventAggregator
        {
            public void PublishEvent<TEvent>(TEvent @event)
                where TEvent : class, IEvent
            {
            }
        }

        [OneTimeSetUp]
        public void OneTimeSetUp()
        {
            if (TableMapping.Mapper.TableMap.Count == 0)
            {
                TableMapping.Map();
            }
        }

        [Test]
        public void missing_filter_should_return_only_monitored_books_without_selected_media_files()
        {
            WithRepository(sut =>
            {
                var ids = sut.GetBookIds(
                    includeUnmonitored: true,
                    mediaType: "ebook",
                    downloaded: null,
                    monitored: null,
                    missing: true);

                Assert.That(ids.OrderBy(id => id), Is.EqualTo(new[] { 1, 4, 5 }));

                var buckets = sut.GetBookBuckets(
                    sortKey: "title",
                    sortDirection: "ASC",
                    includeUnmonitored: true,
                    mediaType: "ebook",
                    downloaded: null,
                    monitored: null,
                    missing: true);

                Assert.That(buckets.TotalCount, Is.EqualTo(3));
            });
        }

        [Test]
        public void missing_search_targets_should_snapshot_ids_grouped_by_local_author()
        {
            WithRepository(sut =>
            {
                var ebookTargets = sut.GetMissingBookSearchTargets(BookMediaType.Ebook, authorId: null);

                Assert.That(ebookTargets.Select(target => (target.AuthorId, target.BookId)),
                    Is.EqualTo(new[] { (10, 1) }));

                // 9 has no file either, but its audiobook edition is not out, so it is not searched yet.
                var scopedAudiobookTargets = sut.GetMissingBookSearchTargets(BookMediaType.Audiobook, authorId: 20);

                Assert.That(scopedAudiobookTargets.Select(target => (target.AuthorId, target.BookId)),
                    Is.EqualTo(new[] { (20, 7) }));
            });
        }

        [Test]
        public void cutoff_unmet_search_targets_should_reuse_cutoff_and_monitoring_semantics()
        {
            WithRepository(sut =>
            {
                var qualitiesBelowCutoff = new List<QualitiesBelowCutoff>
                {
                    new(501, ProfileType.Ebook, new[] { 1 }),
                    new(502, ProfileType.Ebook, new[] { 3 })
                };

                var ebookTargets = sut.GetCutoffUnmetSearchTargets(qualitiesBelowCutoff, BookMediaType.Ebook, authorId: null);
                Assert.That(ebookTargets.Select(target => (target.AuthorId, target.BookId)),
                    Is.EqualTo(new[] { (10, 3), (30, 8) }));

                var otherAuthorTargets = sut.GetCutoffUnmetSearchTargets(qualitiesBelowCutoff, BookMediaType.Ebook, authorId: 30);
                Assert.That(otherAuthorTargets.Select(target => (target.AuthorId, target.BookId)),
                    Is.EqualTo(new[] { (30, 8) }));
            });
        }

        [Test]
        public void calendar_filter_should_use_the_author_setting_for_the_book_media_side()
        {
            WithRepository(sut =>
            {
                var start = DateTime.UtcNow.AddDays(-2);
                var end = DateTime.UtcNow.AddDays(8);

                var allAuthors = sut.BooksBetweenDates(start, end, includeUnmonitored: false);
                // 9: its monitored audiobook edition falls in the range, its own date does not.
                Assert.That(allAuthors.Select(book => book.Id).OrderBy(id => id), Is.EqualTo(new[] { 1, 3, 4, 5, 7, 9 }));

                var oneAuthor = sut.AuthorBooksBetweenDates(new Author { Id = 10 }, start, end, includeUnmonitored: false);
                Assert.That(oneAuthor.Select(book => book.Id).OrderBy(id => id), Is.EqualTo(new[] { 1, 3, 4, 5 }));
            });
        }

        [Test]
        public void wanted_filter_should_apply_missing_filter_and_release_date_cutoff()
        {
            WithRepository(sut =>
            {
                var ids = sut.GetBookIds(
                    includeUnmonitored: true,
                    mediaType: "ebook",
                    downloaded: null,
                    monitored: null,
                    wanted: true);

                Assert.That(ids.OrderBy(id => id), Is.EqualTo(new[] { 1, 4 }));

                var buckets = sut.GetBookBuckets(
                    sortKey: "title",
                    sortDirection: "ASC",
                    includeUnmonitored: true,
                    mediaType: "ebook",
                    downloaded: null,
                    monitored: null,
                    wanted: true);

                Assert.That(buckets.TotalCount, Is.EqualTo(2));
            });
        }

        [Test]
        public void missing_and_wanted_filters_should_honor_the_author_media_gate()
        {
            WithRepository(sut =>
            {
                var missingIds = sut.GetBookIds(
                    includeUnmonitored: true,
                    mediaType: "audiobook",
                    downloaded: null,
                    monitored: null,
                    missing: true);

                Assert.That(missingIds, Is.EqualTo(new[] { 7, 9 }));

                var wantedIds = sut.GetBookIds(
                    includeUnmonitored: true,
                    mediaType: "audiobook",
                    downloaded: null,
                    monitored: null,
                    wanted: true);

                // 9 is not wanted yet: its audiobook edition is not out.
                Assert.That(wantedIds, Is.EqualTo(new[] { 7 }));

                var missingBuckets = sut.GetBookBuckets(
                    sortKey: "title",
                    sortDirection: "ASC",
                    includeUnmonitored: true,
                    mediaType: "audiobook",
                    downloaded: null,
                    monitored: null,
                    missing: true);

                Assert.That(missingBuckets.TotalCount, Is.EqualTo(2));
            });
        }

        [Test]
        public void paged_books_should_sort_by_size_on_disk()
        {
            WithRepository(sut =>
            {
                var descending = sut.GetBooksPaged(
                    offset: 0,
                    pageSize: 100,
                    sortKey: "sizeOnDisk",
                    sortDirection: "DESC",
                    includeUnmonitored: true);

                // Sizes: book 8 = 789 + 790, book 4 = 456, book 3 = 123, the rest have no files.
                Assert.That(descending.Records.Select(book => book.Id),
                    Is.EqualTo(new[] { 8, 4, 3, 9, 7, 6, 5, 2, 1 }));

                var ascending = sut.GetBooksPaged(
                    offset: 0,
                    pageSize: 100,
                    sortKey: "sizeOnDisk",
                    sortDirection: "ASC",
                    includeUnmonitored: true);

                Assert.That(ascending.Records.Select(book => book.Id),
                    Is.EqualTo(new[] { 1, 2, 5, 6, 7, 9, 3, 4, 8 }));
            });
        }

        // Author 10: Alpha 2 (book 3), Alpha 10 (4), Beta 0.5 (1), Beta with no number (2), no series (5, 6).
        // Author 20: no series (9, 7). Author 30: Gamma 1-3 (8).
        [TestCase("ASC", new[] { 3, 4, 1, 2, 5, 6, 9, 7, 8 })]
        [TestCase("DESC", new[] { 8, 7, 9, 2, 1, 4, 3, 6, 5 })]
        public void author_series_sort_should_follow_the_reading_order(string direction, int[] expected)
        {
            WithRepository(
                sut =>
                {
                    var paged = sut.GetBooksPaged(
                        offset: 0,
                        pageSize: 100,
                        sortKey: "authorSeries",
                        sortDirection: direction,
                        includeUnmonitored: true);

                    Assert.That(paged.Records.Select(book => book.Id), Is.EqualTo(expected));

                    var buckets = sut.GetBookBuckets("authorSeries", direction, includeUnmonitored: true);

                    // The letters are the authors', and each one starts at that author's first book.
                    Assert.That(buckets.Buckets, Is.EquivalentTo(new Dictionary<string, int> { ["A"] = 6, ["B"] = 2, ["C"] = 1 }));
                    Assert.That(buckets.CumulativeIndexes["B"], Is.EqualTo(direction == "ASC" ? 6 : 1));
                },
                connection => connection.Execute(@"
                    UPDATE ""Authors"" SET ""Name"" = CASE ""Id"" WHEN 10 THEN 'Ann' WHEN 20 THEN 'bob' ELSE 'Cy' END;
                    UPDATE ""Books"" SET ""SeriesName"" = 'Alpha', ""SeriesPosition"" = '2' WHERE ""Id"" = 3;
                    UPDATE ""Books"" SET ""SeriesName"" = 'alpha', ""SeriesPosition"" = '10' WHERE ""Id"" = 4;
                    UPDATE ""Books"" SET ""SeriesName"" = 'Beta', ""SeriesPosition"" = '0.5' WHERE ""Id"" = 1;
                    UPDATE ""Books"" SET ""SeriesName"" = 'Beta', ""SeriesPosition"" = '' WHERE ""Id"" = 2;
                    UPDATE ""Books"" SET ""SeriesName"" = 'Gamma', ""SeriesPosition"" = '1-3' WHERE ""Id"" = 8;"));
        }

        // By last name, as in the other views, and so are the letters. 30 has no sort name.
        [TestCase("authorTitle")]
        [TestCase("authorSeries")]
        public void author_sorts_should_go_by_last_name(string sortKey)
        {
            WithRepository(
                sut =>
                {
                    var authors = sut.GetBooksPaged(0, 100, sortKey, "ASC", includeUnmonitored: true).Records.Select(book => book.AuthorId).Distinct();
                    Assert.That(authors, Is.EqualTo(new[] { 20, 30, 10 }));

                    var buckets = sut.GetBookBuckets(sortKey, "ASC", includeUnmonitored: true);
                    Assert.That(buckets.CumulativeIndexes, Is.EquivalentTo(new Dictionary<string, int> { ["A"] = 0, ["M"] = 2, ["Z"] = 3 }));
                },
                connection => connection.Execute(@"
                    UPDATE ""Authors"" SET ""Name"" = 'Ann Zed', ""SortNameLastFirst"" = 'zed, ann' WHERE ""Id"" = 10;
                    UPDATE ""Authors"" SET ""Name"" = 'Zoe Adams', ""SortNameLastFirst"" = 'adams, zoe' WHERE ""Id"" = 20;
                    UPDATE ""Authors"" SET ""Name"" = 'Mononym', ""SortNameLastFirst"" = '' WHERE ""Id"" = 30;"));
        }

        // Every other choice of the page's sort menu. Books that are equal follow by title:
        // 4 Audio Only File, 8 Different Profile, 9 Ebook-Dated, 3 Existing, 5 Future Missing,
        // 7 Future-Monitored, 1 Missing Now, 6 Paused, 2 Unmonitored.
        // Folders: 10 has /books/Zed for ebooks and nothing for audiobooks (6), 20 only a root folder
        // (/audio/ + Bob), 30 /Books/ann.
        [TestCase("status", "ASC", new[] { 2, 4, 8, 9, 3, 5, 7, 1, 6 })]
        [TestCase("status", "DESC", new[] { 4, 8, 9, 3, 5, 7, 1, 6, 2 })]
        [TestCase("qualityProfileId", "ASC", new[] { 4, 3, 5, 1, 2, 8, 9, 7, 6 })]
        [TestCase("qualityProfileId", "DESC", new[] { 9, 7, 6, 8, 4, 3, 5, 1, 2 })]
        [TestCase("bookFileCount", "ASC", new[] { 9, 5, 7, 1, 6, 2, 4, 3, 8 })]
        [TestCase("bookFileCount", "DESC", new[] { 8, 4, 3, 9, 5, 7, 1, 6, 2 })]
        [TestCase("path", "ASC", new[] { 9, 7, 8, 4, 3, 5, 1, 2, 6 })]
        [TestCase("path", "DESC", new[] { 4, 3, 5, 1, 2, 8, 9, 7, 6 })]
        [TestCase("authorName", "ASC", new[] { 8, 9, 7, 4, 3, 5, 1, 6, 2 })]
        public void paged_books_should_follow_every_choice_of_the_sort_menu(string sortKey, string direction, int[] expected)
        {
            WithRepository(
                sut =>
                {
                    var paged = sut.GetBooksPaged(0, 100, sortKey, direction, includeUnmonitored: true);
                    var sorted = sut.GetSortedBooks(sortKey, direction, true, null, null, null);

                    Assert.That(paged.Records.Select(book => book.Id), Is.EqualTo(expected));
                    Assert.That(sorted.Select(book => book.Id), Is.EqualTo(expected), "the All formats view");
                },
                connection => connection.Execute(@"
                    UPDATE ""Authors"" SET ""Name"" = 'Zed', ""EbookPath"" = '/books/Zed' WHERE ""Id"" = 10;
                    UPDATE ""Authors"" SET ""Name"" = 'Bob', ""AudiobookPath"" = '', ""AudiobookRootFolderPath"" = '/audio/' WHERE ""Id"" = 20;
                    UPDATE ""Authors"" SET ""Name"" = 'Ann', ""EbookPath"" = '/Books/ann' WHERE ""Id"" = 30;"));
        }

        // Authors has monitored columns of its own, which made these filters fail once it was joined.
        [Test]
        public void sorts_that_join_other_tables_should_work_with_every_filter(
            [Values("authorTitle", "authorSeries", "authorName", "status", "qualityProfileId", "bookFileCount", "path")] string sortKey,
            [Values(null, "audiobook", "ebook")] string mediaType)
        {
            WithRepository(sut =>
            {
                List<int> Ids(string key, bool all, bool? monitored = null, bool? downloaded = null, bool? missing = null, bool? wanted = null)
                {
                    return sut.GetBooksPaged(0, 100, key, "ASC", all, mediaType, downloaded, monitored, missing, wanted)
                        .Records.Select(book => book.Id).ToList();
                }

                Assert.That(Ids(sortKey, false), Is.EquivalentTo(Ids("title", false)));
                Assert.That(Ids(sortKey, true, monitored: true), Is.EquivalentTo(Ids("title", true, monitored: true)));
                Assert.That(Ids(sortKey, true, monitored: false), Is.EquivalentTo(Ids("title", true, monitored: false)));
                Assert.That(Ids(sortKey, true, downloaded: true), Is.EquivalentTo(Ids("title", true, downloaded: true)));
                Assert.That(Ids(sortKey, true, missing: true), Is.EquivalentTo(Ids("title", true, missing: true)));
                Assert.That(Ids(sortKey, true, wanted: true), Is.EquivalentTo(Ids("title", true, wanted: true)));
            });
        }

        [Test]
        public void paged_size_sort_should_preserve_media_type_and_downloaded_filters()
        {
            WithRepository(sut =>
            {
                var ebooks = sut.GetBooksPaged(
                    offset: 0,
                    pageSize: 100,
                    sortKey: "sizeOnDisk",
                    sortDirection: "DESC",
                    includeUnmonitored: true,
                    mediaType: "ebook",
                    downloaded: null);

                Assert.That(ebooks.Records.Select(book => book.Id),
                    Is.EqualTo(new[] { 8, 4, 3, 5, 2, 1 }));

                var audiobooks = sut.GetBooksPaged(
                    offset: 0,
                    pageSize: 100,
                    sortKey: "sizeOnDisk",
                    sortDirection: "DESC",
                    includeUnmonitored: true,
                    mediaType: "audiobook",
                    downloaded: null);

                Assert.That(audiobooks.Records.Select(book => book.Id),
                    Is.EqualTo(new[] { 9, 7, 6 }));

                var downloadedEbooks = sut.GetBooksPaged(
                    offset: 0,
                    pageSize: 100,
                    sortKey: "sizeOnDisk",
                    sortDirection: "DESC",
                    includeUnmonitored: true,
                    mediaType: "ebook",
                    downloaded: true);

                Assert.That(downloadedEbooks.Records.Select(book => book.Id),
                    Is.EqualTo(new[] { 8, 3 }));
            });
        }

        [Test]
        public void find_existing_should_return_partial_results_without_weakening_strict_get()
        {
            WithRepository(sut =>
            {
                Assert.That(
                    sut.FindExisting(new[] { 1, 999, 4 }).Select(book => book.Id).OrderBy(id => id),
                    Is.EqualTo(new[] { 1, 4 }));
                Assert.Throws<ApplicationException>(() => sut.Get(new[] { 1, 999, 4 }).ToList());
            });
        }

        private static void WithRepository(Action<BookRepository> action, Action<SqliteConnection> arrange = null)
        {
            var databasePath = Path.Combine(TestContext.CurrentContext.WorkDirectory, $"book_index_filter_{Guid.NewGuid():N}.db");
            var connectionString = new SqliteConnectionStringBuilder
            {
                DataSource = databasePath,
                Mode = SqliteOpenMode.ReadWriteCreate
            }.ToString();

            try
            {
                using (var connection = new SqliteConnection(connectionString))
                {
                    connection.Open();
                    connection.Execute("PRAGMA journal_mode = MEMORY;");
                    connection.Execute("PRAGMA synchronous = OFF;");
                    CreateSchema(connection);
                    SeedBooks(connection);
                    arrange?.Invoke(connection);
                }

                var database = new Database("main", () =>
                {
                    var conn = new SqliteConnection(connectionString);
                    conn.Open();
                    return conn;
                });

                action(new BookRepository(new MainDatabase(database), new StubEventAggregator()));
            }
            finally
            {
                try
                {
                    if (File.Exists(databasePath))
                    {
                        File.Delete(databasePath);
                    }
                }
                catch
                {
                }
            }
        }

        private static void CreateSchema(SqliteConnection connection)
        {
            connection.Execute(@"
                CREATE TABLE ""Authors"" (
                    ""Id"" INTEGER PRIMARY KEY,
                    ""Name"" TEXT NULL,
                    ""SortName"" TEXT NULL,
                    ""SortNameLastFirst"" TEXT NULL,
                    ""AudiobookMonitored"" INTEGER NULL,
                    ""AudiobookMonitorNewItems"" INTEGER NULL,
                    ""EbookMonitored"" INTEGER NULL,
                    ""EbookMonitorNewItems"" INTEGER NULL,
                    ""AudiobookQualityProfileId"" INTEGER NULL,
                    ""EbookQualityProfileId"" INTEGER NULL,
                    ""AudiobookPath"" TEXT NULL,
                    ""EbookPath"" TEXT NULL,
                    ""AudiobookRootFolderPath"" TEXT NULL,
                    ""EbookRootFolderPath"" TEXT NULL
                );
            ");

            connection.Execute(@"
                CREATE TABLE ""Books"" (
                    ""Id"" INTEGER PRIMARY KEY,
                    ""AuthorId"" INTEGER NOT NULL,
                    ""Title"" TEXT NULL,
                    ""CleanTitle"" TEXT NULL,
                    ""MediaType"" INTEGER NOT NULL,
                    ""AudiobookMonitored"" INTEGER NOT NULL,
                    ""EbookMonitored"" INTEGER NOT NULL,
                    ""ReleaseDate"" TEXT NULL,
                    ""SeriesName"" TEXT NULL,
                    ""SeriesPosition"" TEXT NULL,
                    ""HardcoverBookId"" TEXT NULL
                );
            ");

            connection.Execute(@"
                CREATE TABLE ""Editions"" (
                    ""Id"" INTEGER PRIMARY KEY,
                    ""BookId"" INTEGER NOT NULL,
                    ""Monitored"" INTEGER NOT NULL,
                    ""IsEbook"" INTEGER NOT NULL DEFAULT 0,
                    ""ReleaseDate"" TEXT NULL
                );
            ");

            connection.Execute(@"
                CREATE TABLE ""BookFiles"" (
                    ""Id"" INTEGER PRIMARY KEY,
                    ""EditionId"" INTEGER NOT NULL,
                    ""MediaType"" TEXT NULL,
                    ""Size"" INTEGER NOT NULL,
                    ""Quality"" TEXT NULL
                );
            ");
        }

        private static void SeedBooks(SqliteConnection connection)
        {
            var past = DateTime.UtcNow.AddDays(-1);
            var future = DateTime.UtcNow.AddDays(7);
            var oldRelease = DateTime.UtcNow.AddDays(-100);

            connection.Execute(@"
                INSERT INTO ""Authors"" (""Id"", ""AudiobookMonitored"", ""AudiobookMonitorNewItems"", ""EbookMonitored"", ""EbookMonitorNewItems"", ""AudiobookQualityProfileId"", ""EbookQualityProfileId"")
                VALUES
                    (10, 0, 1, 1, 1, 601, 501),
                    (20, 1, 2, 0, 1, 601, 501),
                    (30, 0, 1, 1, 1, 602, 502);
            ");

            connection.Execute(@"
                INSERT INTO ""Books"" (""Id"", ""AuthorId"", ""Title"", ""CleanTitle"", ""MediaType"", ""AudiobookMonitored"", ""EbookMonitored"", ""ReleaseDate"")
                VALUES
                    (1, 10, 'Missing Now', 'missing now', @ebook, 0, 1, @past),
                    (2, 10, 'Unmonitored Missing', 'unmonitored missing', @ebook, 0, 0, @past),
                    (3, 10, 'Existing Ebook', 'existing ebook', @ebook, 0, 1, @past),
                    (4, 10, 'Audio Only File', 'audio only file', @ebook, 0, 1, @past),
                    (5, 10, 'Future Missing', 'future missing', @ebook, 0, 1, @future),
                    (6, 10, 'Paused Audiobook', 'paused audiobook', @audiobook, 1, 0, @past),
                    (7, 20, 'Future-Monitored Audiobook', 'future monitored audiobook', @audiobook, 1, 0, @past),
                    (8, 30, 'Different Profile Ebook', 'different profile ebook', @ebook, 0, 1, @oldRelease),
                    (9, 20, 'Ebook-Dated Audiobook', 'ebook dated audiobook', @audiobook, 1, 0, @oldRelease);
            ", new
            {
                audiobook = (int)BookMediaType.Audiobook,
                ebook = (int)BookMediaType.Ebook,
                past,
                future,
                oldRelease
            });

            connection.Execute(@"
                INSERT INTO ""Editions"" (""Id"", ""BookId"", ""Monitored"")
                VALUES
                    (10, 1, 1),
                    (11, 1, 1),
                    (20, 2, 1),
                    (30, 3, 1),
                    (40, 4, 1),
                    (50, 5, 1),
                    (60, 6, 1),
                    (70, 7, 1),
                    (80, 8, 1),
                    (81, 8, 1);
            ");

            // Book 9 keeps the ebook's old date; its audiobook edition comes out in three days.
            connection.Execute(@"
                INSERT INTO ""Editions"" (""Id"", ""BookId"", ""Monitored"", ""IsEbook"", ""ReleaseDate"")
                VALUES (90, 9, 1, 0, @soon);
            ", new { soon = DateTime.UtcNow.AddDays(3) });

            connection.Execute(@"
                INSERT INTO ""BookFiles"" (""Id"", ""EditionId"", ""MediaType"", ""Size"", ""Quality"")
                VALUES
                    (300, 30, 'ebook', 123, '{""quality"": 1, ""revision"": {}}'),
                    (400, 40, 'audiobook', 456, '{""quality"": 2, ""revision"": {}}'),
                    (800, 80, 'ebook', 789, '{""quality"": 3, ""revision"": {}}'),
                    (801, 81, 'ebook', 790, '{""quality"": 3, ""revision"": {}}');
            ");
        }
    }
}
