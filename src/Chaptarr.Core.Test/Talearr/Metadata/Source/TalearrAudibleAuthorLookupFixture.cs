using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using NLog;
using NUnit.Framework;
using NzbDrone.Common.Cache;
using NzbDrone.Core.Books;
using NzbDrone.Core.Configuration;
using NzbDrone.Core.MetadataSource;
using NzbDrone.Core.MetadataSource.Audible;
using NzbDrone.Core.MetadataSource.Audible.Resources;
using NzbDrone.Core.MetadataSource.BookInfo;
using NzbDrone.Core.Talearr.Metadata.Source;

namespace Chaptarr.Core.Test.Talearr.Metadata.Source
{
    // Talearr #41: Audible names Matt Fitton on The 10th Doctor Adventures, Volume 1 without an
    // author id, so adding him failed with "Invalid provider ID format" and the book could not be added.
    [TestFixture]
    public class TalearrAudibleAuthorLookupFixture
    {
        private const string Fitton = "hc:318591";

        [Test]
        public void an_audible_author_without_an_id_gets_his_hardcover_id()
        {
            var hardcover = Hardcover(Entry(318591, "Matt Fitton", 90));
            var results = Proxy(hardcover, Listing("B077KJGQWQ", "Matt Fitton", null)).SearchForNewEntity("Doctor Who", "audible");

            Assert.That(results.OfType<Author>().Single().HardcoverAuthorId, Is.EqualTo(Fitton));
            Assert.That(results.OfType<Book>().Single().Author.HardcoverAuthorId, Is.EqualTo(Fitton));
        }

        [Test]
        public void he_is_listed_once_when_audible_gives_his_id_on_another_book()
        {
            var hardcover = Hardcover(Entry(318591, "Matt Fitton", 90));
            var results = Proxy(hardcover, Listing("B077KJGQWQ", "Matt Fitton", null), Listing("B077K77X8J", "Matt Fitton", "B005M37VLG"))
                .SearchForNewEntity("Doctor Who", "audible");

            Assert.That(results.OfType<Author>().Select(a => a.HardcoverAuthorId), Is.EqualTo(new[] { Fitton }));
        }

        [Test]
        public void all_missing_names_are_asked_for_in_one_request()
        {
            var hardcover = Hardcover(Entry(318591, "Matt Fitton", 90), Entry(7, "Una McCormack", 40));
            Proxy(hardcover, Listing("A000000001", "Matt Fitton", null), Listing("A000000002", "Una McCormack", null), Listing("A000000003", "James Goss", "B0117YED0A"))
                .SearchForNewEntity("Doctor Who", "audible");

            Assert.That(hardcover.Asked, Has.Count.EqualTo(1));
            Assert.That(hardcover.Asked[0], Is.EquivalentTo(new[] { "Matt Fitton", "Una McCormack" }));
        }

        [Test]
        public void two_authors_of_the_same_name_and_size_are_not_guessed_between()
        {
            var hardcover = Hardcover(Entry(1, "Matt Fitton", 12), Entry(2, "Matt Fitton", 10));
            var results = Proxy(hardcover, Listing("B077KJGQWQ", "Matt Fitton", null)).SearchForNewEntity("Doctor Who", "audible");

            Assert.That(results.OfType<Author>().Single().HardcoverAuthorId, Is.Null);
        }

        [Test]
        public void the_audible_results_still_come_when_hardcover_does_not_answer()
        {
            var hardcover = Hardcover();
            hardcover.Fails = true;
            var results = Proxy(hardcover, Listing("B077KJGQWQ", "Matt Fitton", null)).SearchForNewEntity("Doctor Who", "audible");

            Assert.That(results, Has.Count.EqualTo(2));
        }

        [Test]
        public void nothing_is_asked_without_a_hardcover_token()
        {
            var hardcover = Hardcover(Entry(318591, "Matt Fitton", 90));
            hardcover.Configured = false;
            Proxy(hardcover, Listing("B077KJGQWQ", "Matt Fitton", null)).SearchForNewEntity("Doctor Who", "audible");

            Assert.That(hardcover.Asked, Is.Empty);
        }

        private static HardcoverAuthorSignature Entry(int id, string name, int books)
        {
            return new HardcoverAuthorSignature { AuthorId = id, Name = name, BooksCount = books };
        }

        private static AudibleCatalogBookResource Listing(string asin, string author, string authorAsin)
        {
            return new AudibleCatalogBookResource
            {
                Asin = asin,
                Title = "Doctor Who " + asin,
                Authors = new List<AudibleCatalogAuthorResource> { new AudibleCatalogAuthorResource { Name = author, Asin = authorAsin } }
            };
        }

        private static HardcoverNames Hardcover(params HardcoverAuthorSignature[] entries)
        {
            var client = (HardcoverNames)(object)DispatchProxy.Create<ITalearrHardcoverMetadataClient, HardcoverNames>();
            client.Entries = entries.ToList();
            return client;
        }

        private static BookInfoProxy Proxy(HardcoverNames hardcover, params AudibleCatalogBookResource[] listings)
        {
            var logger = LogManager.GetCurrentClassLogger();
            var config = DispatchProxy.Create<IConfigService, Config>();
            var audible = DispatchProxy.Create<IAudibleCatalogProxy, Audible>();
            ((Audible)(object)audible).Listings = listings.ToList();
            var gate = new MetadataServerHealthGate(config, new MetadataServerHealthService(logger), logger);

            return new BookInfoProxy(
                httpClient: null,
                cachedHttpClient: null,
                goodreadsSearchProxy: null,
                hardcoverSearchClient: null,
                audibleCatalogProxy: audible,
                authorService: null,
                bookService: null,
                editionService: null,
                configService: config,
                requestBuilder: new MetadataRequestBuilder(config),
                logger: logger,
                cacheManager: new CacheManager(),
                metadataServerHealthGate: gate,
                talearrAudibleSearch: new TalearrAudibleBookSearch(null, null, null, logger, (ITalearrHardcoverMetadataClient)(object)hardcover));
        }

        public class HardcoverNames : DispatchProxy
        {
            public List<HardcoverAuthorSignature> Entries { get; set; }
            public List<List<string>> Asked { get; } = new List<List<string>>();
            public bool Configured { get; set; } = true;
            public bool Fails { get; set; }

            protected override object Invoke(MethodInfo targetMethod, object[] args)
            {
                switch (targetMethod?.Name)
                {
                    case "get_IsConfigured":
                        return Configured;
                    case nameof(ITalearrHardcoverMetadataClient.FindAuthorsByNames):
                        Asked.Add(((IReadOnlyCollection<string>)args[0]).ToList());
                        return Fails ? throw new InvalidOperationException("down") : Entries;
                    default:
                        throw new NotImplementedException(targetMethod?.Name);
                }
            }
        }

        public class Audible : DispatchProxy
        {
            public List<AudibleCatalogBookResource> Listings { get; set; }

            protected override object Invoke(MethodInfo targetMethod, object[] args)
            {
                return targetMethod?.Name == nameof(IAudibleCatalogProxy.SearchBooks) ? Listings : throw new NotImplementedException(targetMethod?.Name);
            }
        }

        public class Config : DispatchProxy
        {
            protected override object Invoke(MethodInfo targetMethod, object[] args)
            {
                return targetMethod?.Name == "get_MetadataServerUrl" ? "http://metadata" : throw new NotImplementedException(targetMethod?.Name);
            }
        }
    }
}
