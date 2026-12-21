using System;
using System.Collections.Generic;
using System.Data;
using System.Linq;
using Dapper;
using Chaptarr.Core.Test.Talearr.Catalog;
using NLog;
using NUnit.Framework;
using NzbDrone.Core.AuthorStats;
using NzbDrone.Core.Books;
using NzbDrone.Core.Datastore;
using NzbDrone.Core.DecisionEngine.Specifications;
using NzbDrone.Core.Parser.Model;
using NzbDrone.Core.Talearr.SharedCopies;

namespace Chaptarr.Core.Test.Talearr.SharedCopies
{
    // Talearr: a book by two authors with its file under one of them (issue #33), against a
    // database built by the real migrations.
    [TestFixture]
    [NonParallelizable]
    public class TalearrSharedCopiesFixture
    {
        private const int Scott = 1;
        private const int Hystad = 2;

        // 1: Scott's listing of the shared audiobook, with the file
        // 2: Hystad's listing of the same audiobook, no file (in the library under Scott)
        // 3: a book only Hystad has, no file (missing)
        // 4: Hystad's ebook listing of the shared book, no file (missing: another format)
        // 5: Hystad's book with no Hardcover id, no file (missing)
        // 6: Scott's book with no Hardcover id, with a file
        private const int OwnerCopy = 1;
        private const int SharedCopy = 2;
        private const int Solo = 3;
        private const int SharedEbook = 4;
        private const int NoIdMissing = 5;
        private const int NoIdWithFile = 6;

        private TalearrMigratedDatabase _db;

        [OneTimeSetUp]
        public void OneTimeSetUp()
        {
            if (TableMapping.Mapper.TableMap.Count == 0)
            {
                TableMapping.Map();
            }
        }

        [SetUp]
        public void SetUp()
        {
            _db = new TalearrMigratedDatabase("talearr_shared_copies");
            Seed();
        }

        [TearDown]
        public void TearDown()
        {
            _db.Dispose();
        }

        private BookRepository Books() => new BookRepository(_db.MainDatabase, new TalearrRecordingEventAggregator());

        private TalearrSharedCopyService Service() => new TalearrSharedCopyService(_db.MainDatabase);

        [Test]
        public void finds_the_listing_that_holds_the_file()
        {
            var owners = Service().FindOwners(Enumerable.Range(1, 6));

            Assert.That(owners.Keys, Is.EquivalentTo(new[] { SharedCopy }));
            Assert.That(owners[SharedCopy].OwnerBookId, Is.EqualTo(OwnerCopy));
            Assert.That(owners[SharedCopy].OwnerAuthorId, Is.EqualTo(Scott));
            Assert.That(owners[SharedCopy].OwnerAuthorName, Is.EqualTo("Jasper T. Scott"));
            Assert.That(owners[SharedCopy].OwnerTitleSlug, Is.EqualTo("slug-1"));
        }

        [Test]
        public void a_long_list_of_ids_gives_the_same_answer()
        {
            var owners = Service().FindOwners(Enumerable.Range(1, 500));

            Assert.That(owners.Keys, Is.EquivalentTo(new[] { SharedCopy }));
        }

        [Test]
        public void wanted_missing_and_missing_searches_leave_the_shared_copy_out()
        {
            var spec = new PagingSpec<Book> { Page = 1, PageSize = 100, SortKey = "Books.Id", SortDirection = SortDirection.Ascending };
            var missing = Books().BooksWithoutFiles(spec).Records.Select(b => b.Id).OrderBy(id => id);
            Assert.That(missing, Is.EqualTo(new[] { Solo, SharedEbook, NoIdMissing }));

            var targets = Books().GetMissingBookSearchTargets(null, null).Select(t => t.BookId).OrderBy(id => id);
            Assert.That(targets, Is.EqualTo(new[] { Solo, SharedEbook, NoIdMissing }));

            var listed = Books().GetBookIds(includeUnmonitored: true, missing: true).OrderBy(id => id);
            Assert.That(listed, Is.EqualTo(new[] { Solo, SharedEbook, NoIdMissing }));
        }

        [Test]
        public void the_shared_copy_is_missing_again_once_the_file_is_gone()
        {
            using (var conn = _db.Open())
            {
                conn.Execute("DELETE FROM \"BookFiles\" WHERE \"Path\" LIKE '%From Beyond%'");
            }

            Assert.That(Service().FindOwners(new[] { SharedCopy }), Is.Empty);

            var targets = Books().GetMissingBookSearchTargets(null, Hystad).Select(t => t.BookId).OrderBy(id => id);
            Assert.That(targets, Does.Contain(SharedCopy));
        }

        [Test]
        public void author_counts_treat_the_shared_copy_as_in_the_library()
        {
            var statistics = new AuthorStatisticsRepository(_db.MainDatabase).AuthorStatistics(Hystad);

            Assert.That(statistics.Single(s => s.BookId == SharedCopy).AvailableBookCount, Is.EqualTo(1));
            Assert.That(statistics.Single(s => s.BookId == SharedCopy).BookFileCount, Is.EqualTo(0));
            Assert.That(statistics.Single(s => s.BookId == Solo).AvailableBookCount, Is.EqualTo(0));
            Assert.That(statistics.Single(s => s.BookId == SharedEbook).AvailableBookCount, Is.EqualTo(0));
        }

        [Test]
        public void specification_rejects_a_release_only_for_the_shared_copy()
        {
            var spec = new TalearrSharedCopySpecification(Service(), LogManager.GetCurrentClassLogger());

            RemoteBook Release(params int[] ids) => new RemoteBook
            {
                Release = new ReleaseInfo { Title = "release" },
                Books = ids.Select(id => new Book { Id = id, Title = "book" }).ToList()
            };

            var rejected = spec.IsSatisfiedBy(Release(SharedCopy), null);
            Assert.That(rejected.Accepted, Is.False);
            Assert.That(rejected.Reason, Is.EqualTo("Already in your library under Jasper T. Scott"));

            Assert.That(spec.IsSatisfiedBy(Release(Solo), null).Accepted, Is.True);
            Assert.That(spec.IsSatisfiedBy(Release(SharedEbook), null).Accepted, Is.True);
            Assert.That(spec.IsSatisfiedBy(Release(OwnerCopy), null).Accepted, Is.True, "upgrades of the copy with the file");
            Assert.That(spec.IsSatisfiedBy(Release(SharedCopy, Solo), null).Accepted, Is.True, "a pack with a missing book");
        }

        private void Seed()
        {
            using var conn = _db.Open();

            AddAuthor(conn, Scott, "Jasper T. Scott");
            AddAuthor(conn, Hystad, "Nathan Hystad");

            AddBook(conn, OwnerCopy, Scott, "From Beyond", 0, "hc:100");
            AddFile(conn, AddEdition(conn, OwnerCopy, "e1"), "/audiobooks/Jasper T. Scott/From Beyond/From Beyond.m4b");

            AddBook(conn, SharedCopy, Hystad, "From Beyond", 0, "hc:100");
            AddEdition(conn, SharedCopy, "e2");

            AddBook(conn, Solo, Hystad, "The Event", 0, "hc:200");
            AddEdition(conn, Solo, "e3");

            AddBook(conn, SharedEbook, Hystad, "From Beyond", 1, "hc:100");
            AddEdition(conn, SharedEbook, "e4");

            AddBook(conn, NoIdMissing, Hystad, "Untracked", 0, string.Empty);
            AddEdition(conn, NoIdMissing, "e5");

            AddBook(conn, NoIdWithFile, Scott, "Untracked", 0, string.Empty);
            AddFile(conn, AddEdition(conn, NoIdWithFile, "e6"), "/audiobooks/Jasper T. Scott/Untracked/Untracked.m4b");
        }

        private void AddAuthor(IDbConnection conn, int id, string name)
        {
            _db.Insert(conn, "Authors", new
            {
                Id = id,
                Name = name,
                CleanName = name.ToLowerInvariant().Replace(" ", string.Empty),
                SortName = name.ToLowerInvariant(),
                TitleSlug = $"author-{id}",
                Path = $"/audiobooks/{name}",
                AudiobookPath = $"/audiobooks/{name}",
                AudiobookRootFolderPath = "/audiobooks",
                Monitored = 1,
                AudiobookMonitored = 1,
                EbookMonitored = 1,
                Added = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc),
                Images = "[]",
                Links = "[]",
                Genres = "[]",
                Ratings = "{}",
                Tags = "[]",
                AddOptions = "{}"
            });
        }

        private void AddBook(IDbConnection conn, int id, int authorId, string title, int mediaType, string hardcoverBookId)
        {
            _db.Insert(conn, "Books", new
            {
                Id = id,
                AuthorId = authorId,
                Title = title,
                CleanTitle = title.ToLowerInvariant(),
                TitleSlug = $"slug-{id}",
                MediaType = mediaType,
                AudiobookMonitored = mediaType == 0 ? 1 : 0,
                EbookMonitored = mediaType == 1 ? 1 : 0,
                AnyEditionOk = 1,
                Added = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc),
                ReleaseDate = new DateTime(2024, 5, 1, 0, 0, 0, DateTimeKind.Utc),
                HardcoverBookId = hardcoverBookId,
                Images = "[]",
                Links = "[]",
                Genres = "[]",
                Ratings = "{}",
                RelatedBooks = "[]",
                AddOptions = "{}"
            });
        }

        private int AddEdition(IDbConnection conn, int bookId, string foreignEditionId)
        {
            return _db.Insert(conn, "Editions", new
            {
                BookId = bookId,
                Title = foreignEditionId,
                ForeignEditionId = foreignEditionId,
                Monitored = 1,
                ReadingFormatId = 2,
                IsEbook = 0,
                ReleaseDate = new DateTime(2024, 5, 1, 0, 0, 0, DateTimeKind.Utc),
                Images = "[]",
                Links = "[]",
                Ratings = "{}"
            });
        }

        private void AddFile(IDbConnection conn, int editionId, string path)
        {
            var added = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
            _db.Insert(conn, "BookFiles", new
            {
                EditionId = editionId,
                Path = path,
                Size = 1024,
                Modified = added,
                DateAdded = added,
                Quality = "{\"quality\":1}",
                MediaInfo = "{}",
                CalibreId = 0,
                Part = 1
            });
        }
    }
}
