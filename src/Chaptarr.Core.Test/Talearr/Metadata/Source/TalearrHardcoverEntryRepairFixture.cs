using System;
using System.Collections.Generic;
using System.Linq;
using NLog;
using NUnit.Framework;
using NzbDrone.Core.Books;
using NzbDrone.Core.MetadataSource.BookInfo.V5;
using NzbDrone.Core.Talearr.Metadata.Source;

namespace Chaptarr.Core.Test.Talearr.Metadata.Source
{
    // Talearr #29: Hardcover lists Nathan Hystad twice, "Nathan Hystad" (hc:356022, 96 books) and
    // "Nathan Hystad, Nathan Hystad" (hc:1071930, 1 book: Baldwin's Legacy Boxed Set). The library
    // author was handed the broken entry, refreshed from it and was renamed to the doubled name.
    [TestFixture]
    public class TalearrHardcoverEntryRepairFixture
    {
        private const string Proper = "hc:356022";
        private const string Broken = "hc:1071930";
        private const string Doubled = "Nathan Hystad, Nathan Hystad";

        [TestCase("Nathan Hystad, Nathan Hystad", true)]
        [TestCase("Nathan Hystad Nathan Hystad", true)]
        [TestCase("J. R. R. Tolkien, J. R. R. Tolkien", true)]
        [TestCase("Nathan Hystad", false)]
        [TestCase("Moby Moby", false)]
        [TestCase("Ford Madox Ford", false)]
        [TestCase("Nathan Hystad, Nathan Hystads", false)]
        [TestCase("", false)]
        [TestCase(null, false)]
        public void a_doubled_name_is_the_name_written_twice(string name, bool doubled)
        {
            Assert.That(TalearrHardcoverAuthorEntry.IsDoubledName(name), Is.EqualTo(doubled));
        }

        [TestCase("Nathan Hystad, Nathan Hystad", "Nathan Hystad")]
        [TestCase("Nathan Hystad Nathan Hystad", "Nathan Hystad")]
        [TestCase(" Nathan Hystad ", "Nathan Hystad")]
        public void the_single_name_is_the_name_written_once(string name, string single)
        {
            Assert.That(TalearrHardcoverAuthorEntry.SingleName(name), Is.EqualTo(single));
        }

        [TestCase("Nathan Hystad", "Nathan Hystad, Nathan Hystad", true)]
        [TestCase("Nathan Hystad, Nathan Hystad", "Nathan Hystad, Nathan Hystad", true)]
        [TestCase("Nathan Hystad", "Jane Doe", true)]
        [TestCase("Nathan Hystad", "Nathan Hystad", false)]
        [TestCase("Nathan Hystad, Nathan Hystad", "Nathan Hystad", false)]
        [TestCase("Dietmar Wehr", "Dietmar Arthur Wehr", false)]
        [TestCase("Nathan Hystad", "nathan hystad", false)]
        public void a_doubled_or_different_entry_name_is_doubtful(string libraryName, string entryName, bool doubtful)
        {
            Assert.That(TalearrHardcoverAuthorEntry.IsDoubtfulEntry(libraryName, entryName), Is.EqualTo(doubtful));
        }

        [Test]
        public void a_doubled_name_is_not_the_same_author_with_middle_names()
        {
            Assert.That(TalearrAuthorNameMatch.SameAuthor("nathan hystad", "nathan hystad nathan hystad"), Is.False);
            Assert.That(TalearrAuthorNameMatch.SameAuthor("dietmar wehr", "dietmar arthur wehr"), Is.True);
        }

        [Test]
        public void the_proper_entry_has_the_same_name_and_more_books()
        {
            var proper = TalearrHardcoverAuthorEntry.PickProperEntry("Nathan Hystad", BrokenEntry(), new[] { BrokenEntry(), ProperEntry() });

            Assert.That(proper?.AuthorId, Is.EqualTo(356022));
        }

        [Test]
        public void no_proper_entry_without_more_books_or_with_two_close_candidates()
        {
            var fewer = new HardcoverAuthorSignature { AuthorId = 5, Name = "Nathan Hystad", BooksCount = 1 };
            var twin = new HardcoverAuthorSignature { AuthorId = 6, Name = "Nathan Hystad", BooksCount = 60 };

            Assert.That(TalearrHardcoverAuthorEntry.PickProperEntry("Nathan Hystad", BrokenEntry(), new[] { fewer }), Is.Null);
            Assert.That(TalearrHardcoverAuthorEntry.PickProperEntry("Nathan Hystad", BrokenEntry(), new[] { ProperEntry(), twin }), Is.Null);
            Assert.That(TalearrHardcoverAuthorEntry.PickProperEntry("Nathan Hystad", BrokenEntry(), new[] { new HardcoverAuthorSignature { AuthorId = 7, Name = "Jane Doe", BooksCount = 300 } }), Is.Null);
        }

        [Test]
        public void a_renamed_author_finds_its_proper_entry()
        {
            var client = new FakeHardcover();
            var subject = Subject(client, new RecordingSettings());

            Assert.That(subject.FindProperEntry(Doubled, Broken, null), Is.EqualTo(Proper));
            Assert.That(client.NameLookups, Is.EqualTo(new[] { "Nathan Hystad" }));
        }

        [Test]
        public void an_author_on_a_broken_entry_finds_its_proper_entry_from_the_entry_name()
        {
            var subject = Subject(new FakeHardcover(), new RecordingSettings());

            Assert.That(subject.FindProperEntry("Nathan Hystad", Broken, Doubled), Is.EqualTo(Proper));
        }

        [Test]
        public void a_fine_entry_costs_no_hardcover_request()
        {
            var client = new FakeHardcover();
            var subject = Subject(client, new RecordingSettings());

            Assert.That(subject.FindProperEntry("Nathan Hystad", Proper, null), Is.Null);
            Assert.That(subject.FindProperEntry("Nathan Hystad", Proper, "Nathan Hystad"), Is.Null);
            Assert.That(client.Requests, Is.EqualTo(0));
        }

        [Test]
        public void answers_are_cached()
        {
            var client = new FakeHardcover();
            var subject = Subject(client, new RecordingSettings());

            subject.FindProperEntry(Doubled, Broken, null);
            subject.FindProperEntry(Doubled, Broken, null);

            Assert.That(client.Requests, Is.EqualTo(2));
        }

        [Test]
        public void a_hardcover_failure_leaves_the_author_alone()
        {
            var client = new FakeHardcover { Fail = true };
            var subject = Subject(client, new RecordingSettings());

            Assert.That(subject.FindProperEntry(Doubled, Broken, null), Is.Null);
        }

        [Test]
        public void moving_the_author_takes_its_audible_settings_along()
        {
            var settings = new RecordingSettings();
            var subject = Subject(new FakeHardcover(), settings);
            var author = new Author { Id = 1, Name = Doubled, HardcoverAuthorId = Broken };

            subject.MoveAuthor(author, Proper);

            Assert.That(author.HardcoverAuthorId, Is.EqualTo(Proper));
            Assert.That(settings.Moves, Is.EqualTo(new[] { (Broken, Proper) }));
        }

        [Test]
        public void audible_settings_move_between_hardcover_ids()
        {
            var (repository, _) = TalearrAudibleBookAddFixture.MemoryConfig.Create();
            var settings = new TalearrAudibleSourceSettings(repository, LogManager.GetCurrentClassLogger());
            settings.SetAuthorSource(Broken, TalearrAudiobookSource.Audible);
            settings.KeepBook(Broken, "1666145408");

            settings.MoveAuthor(Broken, Proper);

            var reloaded = new TalearrAudibleSourceSettings(repository, LogManager.GetCurrentClassLogger());
            Assert.Multiple(() =>
            {
                Assert.That(reloaded.GetAuthorSource(Proper), Is.EqualTo(TalearrAudiobookSource.Audible));
                Assert.That(reloaded.GetAuthorSource(Broken), Is.EqualTo(TalearrAudiobookSource.Hardcover));
                Assert.That(reloaded.GetKeptBooks(Proper), Is.EqualTo(new[] { "1666145408" }));
                Assert.That(reloaded.GetKeptBooks(Broken), Is.Empty);
            });
        }

        [Test]
        public void moving_an_author_with_nothing_to_move_changes_nothing()
        {
            var (repository, _) = TalearrAudibleBookAddFixture.MemoryConfig.Create();
            var settings = new TalearrAudibleSourceSettings(repository, LogManager.GetCurrentClassLogger());
            settings.KeepBook(Proper, "B000000001");

            settings.MoveAuthor(Broken, Proper);

            Assert.That(settings.GetKeptBooks(Proper), Is.EqualTo(new[] { "B000000001" }));
            Assert.That(settings.GetAuthorSource(Proper), Is.EqualTo(TalearrAudiobookSource.Hardcover));
        }

        // Hardcover's three "Baldwin's Legacy" series for the author are one group, the boxed set
        // in it.
        [Test]
        public void hardcover_series_with_the_same_name_are_one_series()
        {
            var series = new List<V5Series>
            {
                Series("hc:56800", "Baldwin's Legacy", ("hc:work:1732765", "1"), ("hc:work:1491562", "4"), ("hc:work:1491561", "5"), ("hc:work:1491560", "6")),
                Series("hc:202294", "Baldwin's Legacy", ("hc:work:938399", "1"), ("hc:work:1192594", "3"), ("hc:work:1491560", "6")),
                Series("hc:315403", "Baldwin\u2019s Legacy", ("hc:work:3069626", "1")),
                Series("hc:1", "The Survivors", ("hc:work:5", "1"))
            };

            TalearrHardcoverMapper.JoinSameNameSeries(series);

            Assert.That(series.Select(s => s.Id), Is.EqualTo(new[] { "hc:56800", "hc:1" }));
            Assert.That(series[0].Books.Select(b => b.BookId), Is.EqualTo(new[]
            {
                "hc:work:1732765", "hc:work:1491562", "hc:work:1491561", "hc:work:1491560", "hc:work:938399", "hc:work:1192594", "hc:work:3069626"
            }));
            Assert.That(series[0].TotalBooks, Is.EqualTo(7));
        }

        [Test]
        public void series_with_different_names_stay_apart()
        {
            var series = new List<V5Series>
            {
                Series("hc:1", "The Survivors", ("hc:work:5", "1")),
                Series("hc:2", "The Survivors: Origins", ("hc:work:6", "1"))
            };

            TalearrHardcoverMapper.JoinSameNameSeries(series);

            Assert.That(series, Has.Count.EqualTo(2));
        }

        [Test]
        public void a_book_carrying_a_kept_audible_asin_is_found_by_it()
        {
            var book = new Book
            {
                Title = "Baldwin\u2019s Legacy Boxed Set",
                Editions = new List<Edition>
                {
                    new Edition { ForeignEditionId = "az:1666145408", Asin = "1666145408" },
                    new Edition { ForeignEditionId = "hc:edition:1" }
                }
            };

            Assert.That(NzbDrone.Core.Books.RefreshAuthorService.TalearrBookAsins(book), Is.EqualTo(new[] { "1666145408" }));
            Assert.That(NzbDrone.Core.Books.RefreshAuthorService.TalearrBookAsins(new Book { Title = "No editions" }), Is.Empty);
        }

        private static V5Series Series(string id, string name, params (string BookId, string Position)[] books)
        {
            return new V5Series
            {
                Id = id,
                HardcoverSeriesId = id,
                Name = name,
                Books = books.Select(b => new V5SeriesBook { BookId = b.BookId, Position = b.Position, IsPrimary = true }).ToList(),
                TotalBooks = books.Length
            };
        }

        private static HardcoverAuthorSignature BrokenEntry() => new HardcoverAuthorSignature { AuthorId = 1071930, Name = Doubled, BooksCount = 1 };

        private static HardcoverAuthorSignature ProperEntry() => new HardcoverAuthorSignature { AuthorId = 356022, Name = "Nathan Hystad", BooksCount = 96 };

        private static TalearrHardcoverEntryRepair Subject(ITalearrHardcoverMetadataClient client, ITalearrAudibleSourceSettings settings)
        {
            return new TalearrHardcoverEntryRepair(client, settings, LogManager.GetCurrentClassLogger(), () => new DateTime(2026, 12, 16, 12, 0, 0, DateTimeKind.Utc));
        }

        private sealed class FakeHardcover : ITalearrHardcoverMetadataClient
        {
            public bool Fail { get; set; }
            public int Requests { get; private set; }
            public List<string> NameLookups { get; } = new List<string>();
            public bool IsConfigured => true;

            public HardcoverAuthorCatalog GetAuthorCatalog(int hardcoverAuthorId, bool useCache = true) => null;

            public Dictionary<int, HardcoverAuthorSignature> GetAuthorSignatures(IReadOnlyCollection<int> hardcoverAuthorIds)
            {
                Requests++;
                if (Fail)
                {
                    throw new TalearrHardcoverException("down");
                }

                return new[] { BrokenEntry(), ProperEntry() }
                    .Where(a => hardcoverAuthorIds.Contains(a.AuthorId))
                    .ToDictionary(a => a.AuthorId);
            }

            public List<HardcoverAuthorSignature> FindAuthorsByNames(IReadOnlyCollection<string> names) => new List<HardcoverAuthorSignature>();

            public List<HardcoverAuthorSignature> FindAuthorsByName(string name)
            {
                Requests++;
                NameLookups.Add(name);
                return new List<HardcoverAuthorSignature> { ProperEntry() };
            }

            public HardcoverBookAuthors GetBookAuthors(int hardcoverBookId) => null;
            public int? GetEditionBookId(int hardcoverEditionId) => null;
            public List<HardcoverEditionHit> FindEditions(IReadOnlyCollection<string> isbns, IReadOnlyCollection<string> asins) => new List<HardcoverEditionHit>();
            public List<HardcoverBookHit> SearchBooks(string query, int limit) => new List<HardcoverBookHit>();
            public TalearrHardcoverClientStatus GetStatus() => new TalearrHardcoverClientStatus();
        }

        internal sealed class RecordingSettings : ITalearrAudibleSourceSettings
        {
            public List<(string From, string To)> Moves { get; } = new List<(string From, string To)>();

            public bool FillEnabled => true;
            public void SetFillEnabled(bool enabled)
            {
            }

            public TalearrAudiobookSource GetAuthorSource(string foreignAuthorId) => TalearrAudiobookSource.Hardcover;
            public bool SetAuthorSource(string foreignAuthorId, TalearrAudiobookSource source) => false;
            public IReadOnlyCollection<string> GetAudibleAuthors() => new List<string>();
            public IReadOnlyCollection<string> GetKeptBooks(string foreignAuthorId) => new List<string>();
            public void KeepBook(string foreignAuthorId, string asin)
            {
            }

            public void ForgetBook(string asin)
            {
            }

            public void MoveAuthor(string fromForeignAuthorId, string toForeignAuthorId) => Moves.Add((fromForeignAuthorId, toForeignAuthorId));
        }
    }
}
