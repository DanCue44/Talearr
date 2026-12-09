using System;
using System.Collections.Generic;
using NLog;
using NUnit.Framework;
using NzbDrone.Core.Books;
using NzbDrone.Core.DecisionEngine;
using NzbDrone.Core.DecisionEngine.Specifications;
using NzbDrone.Core.IndexerSearch.Definitions;
using NzbDrone.Core.Parser.Model;

namespace Chaptarr.Core.Test.DecisionEngine
{
    [TestFixture]
    public class TitleFirstReleaseFixture
    {
        private static Author _author;
        private static Book _book15;
        private static Book _book16;

        [SetUp]
        public void SetUp()
        {
            _author = new Author { Name = "Zogarth" };
            _book15 = new Book { Title = "The Primal Hunter 15: A LitRPG Adventure", SeriesLinks = new List<SeriesBookLink>(), Author = _author };
            _book16 = new Book { Title = "The Primal Hunter 16: A LitRPG Adventure", SeriesLinks = new List<SeriesBookLink>(), Author = _author };
            _author.Books = new List<Book> { _book15, _book16 };
        }

        private static Decision Evaluate(string title)
        {
            var criteria = new BookSearchCriteria
            {
                Author = _author,
                Books = new List<Book> { _book16 },
                AuthorCatalog = new List<Book> { _book15, _book16 }
            };

            var remote = new RemoteBook
            {
                Release = new ReleaseInfo { Title = title, PublishDate = DateTime.UtcNow },
                ParsedBookInfo = NzbDrone.Core.Parser.Parser.ParseBookTitle(title)
            };

            return new ReleaseTitleMatchSpecification(LogManager.GetCurrentClassLogger()).IsSatisfiedBy(remote, criteria);
        }

        [TestCase("The Primal Hunter Book 16 - Zogarth [M4B] [128 Kbps]")]
        [TestCase("The Primal Hunter 16 - Zogarth [M4B] [128 Kbps]")]
        [TestCase("Primal Hunter Book 16 - Zogarth [M4B]")]
        [TestCase("Zogarth - The Primal Hunter Book 16 [M4B]")]
        [TestCase("Zogarth - The Primal Hunter 16 (2026) [M4B]")]
        public void should_accept_release_naming_the_book_with_or_without_book_marker(string title)
        {
            Assert.That(Evaluate(title).Accepted, Is.True);
        }

        [TestCase("The Primal Hunter Book 15 - Zogarth [M4B] [128 Kbps]")]
        [TestCase("Zogarth - The Primal Hunter Book 15 [M4B]")]
        [TestCase("The Primal Hunter Book 1 - Zogarth [M4B]")]
        public void should_reject_release_naming_another_book_of_the_series(string title)
        {
            Assert.That(Evaluate(title).Accepted, Is.False);
        }
    }
}
