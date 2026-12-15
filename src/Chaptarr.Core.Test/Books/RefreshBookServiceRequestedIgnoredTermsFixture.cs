using System;
using System.Collections.Generic;
using System.Linq;
using NLog;
using NUnit.Framework;
using NzbDrone.Core.Books;
using NzbDrone.Core.MediaFiles;
using NzbDrone.Core.Profiles.Metadata;

namespace Chaptarr.Core.Test.Books
{
    // Talearr #29: a requested book whose editions all hold an ignored term ("Boxed Set") was
    // created by the request's author refresh, then deleted by the book refresh as "not found in
    // metadata" because the edition filter applied the ignored terms with no exemption.
    [TestFixture]
    public class RefreshBookServiceRequestedIgnoredTermsFixture
    {
        private sealed class StubAuthorService : IAuthorService
        {
            private readonly Dictionary<int, Author> _authors;

            public StubAuthorService(params Author[] authors)
            {
                _authors = authors.ToDictionary(a => a.Id);
            }

            public Author GetAuthor(int authorId)
            {
                return _authors.TryGetValue(authorId, out var author) ? author : null;
            }

            public List<Author> GetAuthors(IEnumerable<int> authorIds) => throw new NotImplementedException();
            public Author AddAuthor(Author newAuthor, bool doRefresh) => throw new NotImplementedException();
            public List<Author> AddAuthors(List<Author> newAuthors, bool doRefresh) => throw new NotImplementedException();
            public Author FindByProviderId(string provider, string providerId) => throw new NotImplementedException();
            public Author FindByName(string title) => throw new NotImplementedException();
            public Author FindByNameInexact(string title) => throw new NotImplementedException();
            public List<Author> GetCandidates(string title) => throw new NotImplementedException();
            public List<Author> GetReportCandidates(string reportTitle) => throw new NotImplementedException();
            public void DeleteAuthor(int authorId, bool deleteFiles, bool addImportListExclusion = false) => throw new NotImplementedException();
            public List<Author> GetAllAuthors(bool bypassCache = false) => throw new NotImplementedException();
            public Dictionary<int, List<int>> GetAllAuthorTags() => throw new NotImplementedException();
            public List<Author> AllForTag(int tagId) => throw new NotImplementedException();
            public Author UpdateAuthor(Author author) => throw new NotImplementedException();
            public Author UpdateAuthorProgressiveSettings(Author author, int? audiobookQualityProfileId, int? audiobookMetadataProfileId, int? audiobookMonitorExisting, bool? audiobookMonitorFuture, int? ebookQualityProfileId, int? ebookMetadataProfileId, int? ebookMonitorExisting, bool? ebookMonitorFuture, string rootFolderPath) => throw new NotImplementedException();
            public List<Author> UpdateAuthors(List<Author> authors, bool useExistingRelativeFolder) => throw new NotImplementedException();
            public Dictionary<int, string> AllAuthorPaths() => throw new NotImplementedException();
            public bool AuthorPathExists(string folder) => throw new NotImplementedException();
            public void RemoveAddOptions(Author author) => throw new NotImplementedException();
            public void SetMediaTypeMonitoring(int authorId, string mediaType, bool monitored) => throw new NotImplementedException();
            public long GetAuthorSizeForMediaType(int authorId, string mediaType) => throw new NotImplementedException();
            public void UpdateLastSelectedMediaType(int authorId, string mediaType) => throw new NotImplementedException();
            public List<Book> GetAuthorBooksFromCache(int authorId) => throw new NotImplementedException();
            public List<int> GetAuthorIdsByMetadataProfileId(int metadataProfileId) => new List<int>();
            public void ClearAuthorCache() => throw new NotImplementedException();
        }

        private sealed class StubMediaFileService : IMediaFileService
        {
            public BookFile Add(BookFile bookFile) => throw new NotImplementedException();
            public void AddMany(List<BookFile> bookFiles) => throw new NotImplementedException();
            public void Update(BookFile bookFile) => throw new NotImplementedException();
            public void Update(List<BookFile> bookFiles) => throw new NotImplementedException();
            public void Delete(BookFile bookFile, DeleteMediaFileReason reason) => throw new NotImplementedException();
            public void DeleteMany(List<BookFile> bookFiles, DeleteMediaFileReason reason) => throw new NotImplementedException();
            public List<System.IO.Abstractions.IFileInfo> FilterUnchangedFiles(List<System.IO.Abstractions.IFileInfo> files, FilterFilesType filter) => files;
            public List<BookFile> GetFilesByAuthor(int authorId) => throw new NotImplementedException();
            public List<BookFile> GetFilesByBook(int bookId) => new List<BookFile>();
            public List<BookFile> GetFilesByBooks(List<int> bookIds) => throw new NotImplementedException();
            public List<BookFile> GetFilesByEdition(int editionId) => new List<BookFile>();
            public List<BookFile> GetUnmappedFiles() => throw new NotImplementedException();
            public BookFile Get(int id) => throw new NotImplementedException();
            public List<BookFile> Get(IEnumerable<int> ids) => throw new NotImplementedException();
            public List<BookFile> GetFilesWithBasePath(string path) => throw new NotImplementedException();
            public List<BookFile> GetFilesWithBasePath(string path, string mediaType) => throw new NotImplementedException();
            public List<BookFile> GetFileWithPath(List<string> path) => throw new NotImplementedException();
            public BookFile GetFileWithPath(string path) => throw new NotImplementedException();
            public void UpdateMediaInfo(List<BookFile> bookFiles) => throw new NotImplementedException();
            public List<BookFile> GetFilesByAuthorAndMediaType(int authorId, string mediaType) => throw new NotImplementedException();
        }

        // Runs the real refresh up to the point where it has decided whether the remote book is
        // usable (and which editions it keeps) or the local row is deleted. The rest of the refresh
        // needs the database, so a found remote book is recorded and the refresh stops there.
        private sealed class TestableRefreshBookService : RefreshBookService
        {
            public TestableRefreshBookService(IAuthorService authorService)
                : base(bookService: null,
                    authorService: authorService,
                    rootFolderService: null,
                    editionService: null,
                    authorInfo: null,
                    bookInfo: null,
                    refreshEditionService: null,
                    mediaFileService: new StubMediaFileService(),
                    historyService: null,
                    eventAggregator: null,
                    checkIfBookShouldBeRefreshed: null,
                    editionSelector: new EditionSelector(LogManager.GetCurrentClassLogger()),
                    editionMetadataProfileFilter: new NzbDrone.Core.Books.Services.EditionMetadataProfileFilter(new TestTermMatcherService()),
                    mediaCoverService: null,
                    logger: LogManager.GetCurrentClassLogger())
            {
            }

            public Book RemoteBook { get; private set; }
            public List<Edition> RetainedEditions { get; private set; }
            public List<int> DeletedBookIds { get; } = new List<int>();

            protected override RemoteData GetRemoteData(Book local, List<Book> remote, Author data)
            {
                RemoteBook = null;
                RetainedEditions = null;

                var result = base.GetRemoteData(local, remote, data);
                if (result.Entity == null)
                {
                    return result;
                }

                RemoteBook = result.Entity;
                RetainedEditions = GetRemoteChildren(local, result.Entity);
                return new RemoteData();
            }

            protected override bool ShouldDelete(Book local)
            {
                return RemoteBook == null && base.ShouldDelete(local);
            }

            protected override bool IsKeptWithoutRemote(Book local)
            {
                return true;
            }

            protected override void DeleteEntity(Book local, bool deleteFiles)
            {
                DeletedBookIds.Add(local.Id);
            }
        }

        private const string BoxedSetTitle = "Baldwin's Legacy Boxed Set: Baldwin's Legacy Series, Books 1-6";

        private TestableRefreshBookService _service;
        private Book _local;

        [SetUp]
        public void SetUp()
        {
            var author = new Author
            {
                Id = 42,
                AudiobookMetadataProfile = new MetadataProfile
                {
                    AllowedLanguages = "eng",
                    Ignored = new List<string> { "Boxed Set" }
                }
            };

            _service = new TestableRefreshBookService(new StubAuthorService(author));

            // A fresh request's row: not yet monitored, no files, nothing pinning it.
            _local = new Book
            {
                Id = 7,
                MediaType = BookMediaType.Audiobook,
                Title = BoxedSetTitle,
                HardcoverBookId = "1666145408",
                AnyEditionOk = true,
                Editions = new List<Edition>(),
                BookFiles = new List<BookFile>()
            };
            _local.AuthorId = 42;
        }

        private static Book Remote(params Edition[] editions)
        {
            return new Book
            {
                Title = BoxedSetTitle,
                HardcoverBookId = "1666145408",
                MediaType = BookMediaType.Audiobook,
                Editions = editions.ToList()
            };
        }

        private static Edition BoxedSetAudio(string id = "az-boxed", string language = "eng")
        {
            return new Edition { ForeignEditionId = id, Title = BoxedSetTitle, Language = language, ReadingFormatId = 2 };
        }

        private bool Refresh(Book remote, Func<Book, bool> requested)
        {
            var books = new List<Book> { _local };
            var remoteBooks = new List<Book> { remote };

            return requested == null
                ? _service.RefreshBookInfo(books, remoteBooks, null, true, false, null)
                : _service.RefreshBookInfo(books, remoteBooks, null, true, false, null, requested);
        }

        [Test]
        public void should_keep_requested_book_whose_editions_all_hold_an_ignored_term()
        {
            Refresh(Remote(BoxedSetAudio()), b => b.Id == _local.Id);

            Assert.That(_service.DeletedBookIds, Is.Empty);
            Assert.That(_service.RemoteBook, Is.Not.Null);
            Assert.That(_service.RetainedEditions.Select(e => e.ForeignEditionId).ToList(),
                Is.EqualTo(new List<string> { "az-boxed" }));
        }

        [Test]
        public void should_still_apply_language_rules_to_a_requested_book()
        {
            Refresh(Remote(BoxedSetAudio(), BoxedSetAudio("az-boxed-fra", "fra")), b => b.Id == _local.Id);

            Assert.That(_service.RetainedEditions.Select(e => e.ForeignEditionId).ToList(),
                Is.EqualTo(new List<string> { "az-boxed" }));
        }

        [Test]
        public void should_delete_unrequested_book_whose_editions_all_hold_an_ignored_term()
        {
            Refresh(Remote(BoxedSetAudio()), null);

            Assert.That(_service.RemoteBook, Is.Null);
            Assert.That(_service.DeletedBookIds, Is.EqualTo(new List<int> { _local.Id }));
        }

        [Test]
        public void should_delete_book_when_the_request_names_a_different_book()
        {
            Refresh(Remote(BoxedSetAudio()), b => b.Id == _local.Id + 1);

            Assert.That(_service.RemoteBook, Is.Null);
            Assert.That(_service.DeletedBookIds, Is.EqualTo(new List<int> { _local.Id }));
        }

        [Test]
        public void should_filter_ignored_term_editions_when_not_requested()
        {
            var plain = new Edition { ForeignEditionId = "az-plain", Title = "Baldwin's Legacy", Language = "eng", ReadingFormatId = 2 };

            Refresh(Remote(BoxedSetAudio(), plain), null);

            Assert.That(_service.DeletedBookIds, Is.Empty);
            Assert.That(_service.RetainedEditions.Select(e => e.ForeignEditionId).ToList(),
                Is.EqualTo(new List<string> { "az-plain" }));
        }

        [Test]
        public void should_forget_the_requested_books_after_the_requested_refresh()
        {
            Refresh(Remote(BoxedSetAudio()), b => b.Id == _local.Id);
            Assert.That(_service.DeletedBookIds, Is.Empty);

            Refresh(Remote(BoxedSetAudio()), null);

            Assert.That(_service.RemoteBook, Is.Null);
            Assert.That(_service.DeletedBookIds, Is.EqualTo(new List<int> { _local.Id }));
        }
    }
}
