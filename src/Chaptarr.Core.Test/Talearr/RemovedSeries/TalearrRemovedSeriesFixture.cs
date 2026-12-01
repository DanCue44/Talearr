using System.Collections.Generic;
using System.Linq;
using Chaptarr.Core.Test.Talearr.BookEdits;
using Chaptarr.Core.Test.Talearr.Recordings;
using NLog;
using NUnit.Framework;
using NzbDrone.Core.Books;
using NzbDrone.Core.Talearr.RemovedSeries;

namespace Chaptarr.Core.Test.Talearr.RemovedSeries
{
    // Talearr #14: The Renegade Star Universe listed beside Renegade Star, removed from the
    // author page.
    [TestFixture]
    public class TalearrRemovedSeriesFixture
    {
        private const int AuthorId = 80;

        private TalearrTestFolder _folder;
        private FakeBookEditLibrary _library;
        private TalearrRemovedSeriesService _service;
        private Series _universe;
        private Series _universeEbook;
        private Series _renegadeStar;
        private Book _book1;

        [SetUp]
        public void SetUp()
        {
            _folder = new TalearrTestFolder();
            var logger = LogManager.GetLogger("TalearrTest");
            _library = new FakeBookEditLibrary();
            _service = new TalearrRemovedSeriesService(new TalearrRemovedSeriesStore(_folder.CreateDatabase(), logger), _library, logger);

            _universe = _library.AddSeries(new Series { Title = "The Renegade Star Universe", MediaType = BookMediaType.Audiobook, HardcoverSeriesId = "hc:9001" });
            _universeEbook = _library.AddSeries(new Series { Title = "The Renegade Star Universe", MediaType = BookMediaType.Ebook, HardcoverSeriesId = "hc:9001" });
            _renegadeStar = _library.AddSeries(new Series { Title = "Renegade Star", MediaType = BookMediaType.Audiobook, HardcoverSeriesId = "hc:41000", AmazonSeriesAsin = "az:B07X" });

            _book1 = AddBook(1, BookMediaType.Audiobook);
            var book2 = AddBook(2, BookMediaType.Audiobook);
            var ebook1 = AddBook(3, BookMediaType.Ebook);

            _library.Link(_universe, _book1, "1");
            _library.Link(_universe, book2, "2");
            _library.Link(_universeEbook, ebook1, "1");
            _library.Link(_renegadeStar, _book1, "1");
            _library.Link(_renegadeStar, book2, "2");

            _book1.SeriesId = _universe.Id;
            _book1.SeriesName = _universe.Title;
            _book1.SeriesPosition = "1";
        }

        [TearDown]
        public void TearDown()
        {
            _folder.Dispose();
        }

        private Book AddBook(int id, BookMediaType mediaType)
        {
            var book = new Book { Id = id, Title = $"Book {id}", MediaType = mediaType, AuthorId = AuthorId };
            _library.Books.Add(book);
            return book;
        }

        [Test]
        public void removing_a_series_drops_both_formats_and_moves_the_main_series()
        {
            var result = _service.Remove(_universe.Id, AuthorId);

            Assert.Multiple(() =>
            {
                Assert.That(result.Status, Is.EqualTo(TalearrRemoveSeriesStatus.Removed));
                Assert.That(result.BooksUnlinked, Is.EqualTo(3));
                Assert.That(_library.Series.Select(s => s.Title), Is.EqualTo(new[] { "Renegade Star" }));
                Assert.That(_library.Links.All(l => l.SeriesId == _renegadeStar.Id), Is.True);
                Assert.That(_book1.SeriesId, Is.EqualTo(_renegadeStar.Id));
                Assert.That(_book1.SeriesName, Is.EqualTo("Renegade Star"));
                Assert.That(_service.GetForAuthor(AuthorId).Single().ProviderIds, Is.EqualTo(new[] { "hc:9001" }));
            });
        }

        [Test]
        public void a_refresh_leaves_out_a_removed_series_under_any_of_its_ids()
        {
            _service.Remove(_renegadeStar.Id, AuthorId);

            var remote = new List<Series>
            {
                new Series { Title = "Renegade Star", AmazonSeriesAsin = "az:B07X" },
                new Series { Title = "The Renegade Star Universe", HardcoverSeriesId = "hc:9001" }
            };

            Assert.That(_service.FilterRemote(remote).Select(s => s.Title), Is.EqualTo(new[] { "The Renegade Star Universe" }));
        }

        [Test]
        public void a_restored_series_comes_back_on_refresh()
        {
            var entry = _service.Remove(_universe.Id, AuthorId).Entry;

            Assert.That(_service.Restore(entry.Id), Is.True);

            var remote = new List<Series> { new Series { Title = "The Renegade Star Universe", HardcoverSeriesId = "hc:9001" } };
            Assert.That(_service.FilterRemote(remote).Count, Is.EqualTo(1));
            Assert.That(_service.GetForAuthor(AuthorId), Is.Empty);
        }

        [Test]
        public void a_series_made_in_edit_details_is_not_removed_here()
        {
            var own = _library.AddSeries(new Series { Title = "My Order", MediaType = BookMediaType.Audiobook });
            _library.Link(own, _book1, "1");

            var result = _service.Remove(own.Id, AuthorId);

            Assert.That(result.Status, Is.EqualTo(TalearrRemoveSeriesStatus.NotFromMetadata));
            Assert.That(_library.Series.Any(s => s.Id == own.Id), Is.True);
        }

        [Test]
        public void a_book_refresh_that_puts_the_removed_series_back_as_main_is_undone()
        {
            _service.Remove(_universe.Id, AuthorId);
            _book1.SeriesId = null;
            _book1.SeriesName = "The Renegade Star Universe";

            _service.ReapplyAuthor(AuthorId);

            Assert.That(_book1.SeriesName, Is.EqualTo("Renegade Star"));
        }
    }
}
