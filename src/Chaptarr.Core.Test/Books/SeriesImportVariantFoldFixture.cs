using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using NLog;
using NUnit.Framework;
using NzbDrone.Core.Books;
using NzbDrone.Core.Books.Events;
using NzbDrone.Core.Datastore;
using NzbDrone.Core.MediaFiles;

namespace Chaptarr.Core.Test.Books
{
    // Routes the few interface methods a test needs to lambdas; any other call fails loudly.
    public class RoutedProxy<T> : DispatchProxy
    {
        public Dictionary<string, Func<object[], object>> Routes { get; } = new Dictionary<string, Func<object[], object>>();

        public static T Create(Dictionary<string, Func<object[], object>> routes)
        {
            var proxy = DispatchProxy.Create<T, RoutedProxy<T>>();
            foreach (var route in routes)
            {
                ((RoutedProxy<T>)(object)proxy).Routes[route.Key] = route.Value;
            }

            return proxy;
        }

        protected override object Invoke(MethodInfo targetMethod, object[] args)
        {
            var key = $"{targetMethod.Name}/{args?.Length ?? 0}";
            if (Routes.TryGetValue(key, out var route))
            {
                return route(args);
            }

            throw new NotSupportedException($"{typeof(T).Name}.{key} is not routed in this test");
        }
    }

    [TestFixture]
    public class SeriesImportVariantFoldFixture
    {
        private List<Series> _series;
        private List<SeriesBookLink> _links;
        private List<Book> _books;
        private SeriesImportVariantService _service;
        private Series _base;

        [SetUp]
        public void SetUp()
        {
            _series = new List<Series>();
            _links = new List<SeriesBookLink>();
            _books = new List<Book>();

            var seriesService = RoutedProxy<ISeriesService>.Create(new Dictionary<string, Func<object[], object>>
            {
                ["GetAllSeries/0"] = _ => _series.ToList(),
                ["Delete/1"] = a => { _series.RemoveAll(s => s.Id == (int)a[0]); return null; },
                ["GetByAuthorId/1"] = _ => _series.Where(s => _links.Any(l => l.SeriesId == s.Id)).ToList(),
            });
            var linkService = RoutedProxy<ISeriesBookLinkService>.Create(new Dictionary<string, Func<object[], object>>
            {
                ["GetLinksBySeries/1"] = a => _links.Where(l => l.SeriesId == (int)a[0]).ToList(),
                ["InsertMany/1"] = a => { _links.AddRange((List<SeriesBookLink>)a[0]); return null; },
                ["DeleteMany/1"] = a => { var gone = (List<SeriesBookLink>)a[0]; _links.RemoveAll(l => gone.Contains(l)); return null; },
            });
            var bookService = RoutedProxy<IBookService>.Create(new Dictionary<string, Func<object[], object>>
            {
                ["GetBooks/1"] = a => { var ids = ((IEnumerable<int>)a[0]).ToHashSet(); return _books.Where(b => ids.Contains(b.Id)).ToList(); },
            });

            var logger = LogManager.GetLogger("TalearrTest");
            _service = new SeriesImportVariantService(
                seriesService,
                bookService,
                linkService,
                null,
                new MultiCopySeriesService(seriesService, linkService, logger),
                null,
                null,
                logger);

            _base = AddSeries(new Series { Id = 1, Title = "The Messenger", HardcoverSeriesId = "hc:41493", MediaType = BookMediaType.Audiobook });
        }

        private Series AddSeries(Series series)
        {
            _series.Add(series);
            return series;
        }

        private Book AddBook(int id, string narrator, bool owned)
        {
            var book = new Book { Id = id, Title = $"Book {id}", Narrator = narrator, MediaType = BookMediaType.Audiobook };
            book.LazyBookFiles = new LazyLoaded<List<BookFile>>(owned ? new List<BookFile> { new BookFile { Id = id } } : new List<BookFile>());
            _books.Add(book);
            return book;
        }

        private void Link(Series series, Book book, string position, string type)
        {
            _links.Add(new SeriesBookLink
            {
                Id = _links.Count + 1,
                SeriesId = series.Id,
                BookId = book.Id,
                Position = position,
                SeriesPosition = int.Parse(position),
                IsPrimary = true,
                SeriesInstanceType = type
            });
        }

        private Series AddCopy(int id, string narrator)
        {
            return AddSeries(new Series { Id = id, Title = "The Messenger", Narrator = narrator, BaseSeriesId = "hc:41493", HardcoverSeriesId = "hc:41493", MediaType = BookMediaType.Audiobook });
        }

        [Test]
        public void a_single_narrator_copy_is_folded_back_into_the_series()
        {
            var copy = AddCopy(2, "Jeffrey Kafer");
            Link(_base, AddBook(10, "Jeffrey Kafer", owned: false), "1", "original");
            Link(copy, AddBook(14, "Jeffrey Kafer", owned: true), "5", "narrator_variant");

            Assert.That(_service.FoldSingleNarratorVariants(_base), Is.True);

            Assert.Multiple(() =>
            {
                Assert.That(_series.Select(s => s.Id), Is.EqualTo(new[] { _base.Id }));
                Assert.That(_links.Select(l => (l.SeriesId, l.BookId, l.Position, l.SeriesInstanceType)),
                    Is.EquivalentTo(new[] { (1, 10, "1", "original"), (1, 14, "5", "original") }));
            });
        }

        [Test]
        public void an_author_refresh_folds_a_copy_that_took_every_book()
        {
            var copy = AddCopy(2, "Jeffrey Kafer");
            Link(copy, AddBook(14, "Jeffrey Kafer", owned: true), "5", "narrator_variant");

            _service.HandleAsync(new AuthorRefreshCompleteEvent(new Author { Id = 80 }));

            Assert.That(_series.Select(s => s.Id), Is.EqualTo(new[] { _base.Id }));
            Assert.That(_links.Select(l => (l.SeriesId, l.BookId, l.SeriesInstanceType)), Is.EqualTo(new[] { (1, 14, "original") }));
        }

        [Test]
        public void two_owned_narrations_keep_their_copies()
        {
            var kafer = AddCopy(2, "Jeffrey Kafer");
            var other = AddCopy(3, "Someone Else");
            Link(kafer, AddBook(14, "Jeffrey Kafer", owned: true), "5", "narrator_variant");
            Link(other, AddBook(15, "Someone Else", owned: true), "5", "narrator_variant");

            Assert.That(_service.FoldSingleNarratorVariants(_base), Is.False);
            Assert.That(_series.Count, Is.EqualTo(3));
            Assert.That(_links.Count, Is.EqualTo(2));
        }

        [Test]
        public void one_narrator_without_a_copy_skips_creating_one()
        {
            Link(_base, AddBook(14, "Jeffrey Kafer", owned: true), "5", "original");

            Assert.That(_service.FoldSingleNarratorVariants(_base), Is.True);
            Assert.That(_series.Count, Is.EqualTo(1));
            Assert.That(_links.Single().SeriesId, Is.EqualTo(_base.Id));
        }
    }
}
