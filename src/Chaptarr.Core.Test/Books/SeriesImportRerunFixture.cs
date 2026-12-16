using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using NLog;
using NUnit.Framework;
using NzbDrone.Core.Books;
using NzbDrone.Core.Books.Events;
using NzbDrone.Core.Messaging.Events;
using NzbDrone.Core.MetadataSource;

namespace Chaptarr.Core.Test.Books
{
    // Talearr #29: a refresh that finished while the author's series pass was still running was
    // dropped, so a book that refresh had just added (the requested Baldwin's Legacy Boxed Set)
    // waited for the next refresh to join its series.
    [TestFixture]
    public class SeriesImportRerunFixture
    {
        private Author _author;
        private SeriesImportService _subject;
        private RefreshSeriesProxy _refreshSeries;

        [SetUp]
        public void SetUp()
        {
            _author = new Author { Id = 1, Name = "Nathan Hystad", HardcoverAuthorId = "hc:356022" };

            var authorService = DispatchProxy.Create<IAuthorService, SeriesImportProviderIdentityFixture.AuthorServiceProxy>();
            ((SeriesImportProviderIdentityFixture.AuthorServiceProxy)(object)authorService).Authors = new List<Author> { _author };

            var bookService = DispatchProxy.Create<IBookService, SeriesImportProviderIdentityFixture.BookServiceProxy>();
            ((SeriesImportProviderIdentityFixture.BookServiceProxy)(object)bookService).Books = new List<Book>
            {
                new Book { Id = 1, AuthorId = _author.Id, Title = "Confrontation" }
            };

            var refreshSeries = DispatchProxy.Create<IRefreshSeriesService, RefreshSeriesProxy>();
            _refreshSeries = (RefreshSeriesProxy)(object)refreshSeries;

            _subject = new SeriesImportService(
                authorService,
                DispatchProxy.Create<ISeriesService, SeriesImportProviderIdentityFixture.SeriesServiceProxy>(),
                bookService,
                refreshSeries,
                DispatchProxy.Create<IProvideAuthorInfo, SeriesImportProviderIdentityFixture.ThrowingProxy<IProvideAuthorInfo>>(),
                DispatchProxy.Create<IEventAggregator, SeriesImportProviderIdentityFixture.ThrowingProxy<IEventAggregator>>(),
                LogManager.GetCurrentClassLogger());
            _subject.RunInBackground = action => action();
        }

        [Test]
        public void a_refresh_that_finishes_during_the_series_pass_runs_it_again_with_its_snapshot()
        {
            var first = Snapshot("first");
            var second = Snapshot("second");
            var third = Snapshot("third");
            _refreshSeries.DuringFirstCall = () =>
            {
                _subject.Handle(new AuthorRefreshCompleteEvent(second));
                _subject.Handle(new AuthorRefreshCompleteEvent(third));
            };

            _subject.Handle(new AuthorRefreshCompleteEvent(first));

            Assert.That(_refreshSeries.Snapshots, Is.EqualTo(new[] { "first", "third" }));
        }

        [Test]
        public void a_later_refresh_runs_the_pass_again()
        {
            _subject.Handle(new AuthorRefreshCompleteEvent(Snapshot("first")));
            _subject.Handle(new AuthorRefreshCompleteEvent(Snapshot("second")));

            Assert.That(_refreshSeries.Snapshots, Is.EqualTo(new[] { "first", "second" }));
        }

        private Author Snapshot(string tag)
        {
            return new Author
            {
                Id = _author.Id,
                Name = _author.Name,
                Series = new List<Series> { new Series { Title = tag } }
            };
        }

        public class RefreshSeriesProxy : DispatchProxy
        {
            public Action DuringFirstCall { get; set; }
            public List<string> Snapshots { get; } = new List<string>();

            protected override object Invoke(MethodInfo targetMethod, object[] args)
            {
                if (targetMethod?.Name == nameof(IRefreshSeriesService.RefreshSeriesInfo))
                {
                    Snapshots.Add(((List<Series>)args[1]).Single().Title);
                    var during = DuringFirstCall;
                    DuringFirstCall = null;
                    during?.Invoke();
                    return true;
                }

                throw new NotImplementedException($"Test proxy does not implement IRefreshSeriesService.{targetMethod?.Name}");
            }
        }
    }
}
