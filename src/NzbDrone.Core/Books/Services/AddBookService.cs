using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using FluentValidation;
using FluentValidation.Results;
using NLog;
using NzbDrone.Common.Extensions;
using NzbDrone.Core.Books.Services;
using NzbDrone.Core.Exceptions;
using NzbDrone.Core.Datastore;
using NzbDrone.Core.ImportLists.Exclusions;
using NzbDrone.Core.MetadataSource;
using NzbDrone.Core.Organizer;
using NzbDrone.Core.Profiles.Metadata;
using NzbDrone.Core.Books.Calibre;
using NzbDrone.Core.Books.Commands;
using NzbDrone.Core.Messaging.Commands;
using NzbDrone.Core.Talearr.Catalog;
using NzbDrone.Core.Talearr.Metadata.Source;

namespace NzbDrone.Core.Books
{
    public interface IAddBookService
    {
        Task<Book> AddBook(Book book, bool doRefresh = true);
        Task<List<Book>> AddBooks(List<Book> books, bool doRefresh = true);
    }

    public class AddBookService : IAddBookService
    {
        private readonly IAuthorService _authorService;
        private readonly IAuthorLibraryService _authorLibraryService;
        private readonly IBookService _bookService;
        private readonly IBookMonitoredService _bookMonitoredService;
        private readonly IBookAddedService _bookAddedService;
        private readonly IProvideBookInfo _bookInfo;
        private readonly IImportListExclusionService _importListExclusionService;
        private readonly ISeriesBookLinkService _seriesBookLinkService;
        private readonly ISeriesService _seriesService;
        private readonly IProvideAuthorInfo _authorInfo;
        private readonly IBuildFileNames _filenameBuilder;
        private readonly IMonitoringService _monitoringService;
        private readonly Logger _logger;
        private readonly IMetadataProfileService _metadataProfileService;
        private readonly IEditionService _editionService;
        private readonly IEditionSelector _editionSelector;
        private readonly IEditionMetadataProfileFilter _editionMetadataProfileFilter;
        private readonly ITalearrAudibleSourceSettings _talearrAudibleSettings;
        private readonly ITalearrSourcePayloads _talearrSource;
        private readonly IManageCommandQueue _commandQueue;

        public AddBookService(IAuthorService authorService,
                               IAuthorLibraryService authorLibraryService,
                               IBookService bookService,
                               IBookMonitoredService bookMonitoredService,
                               IBookAddedService bookAddedService,
                               IProvideBookInfo bookInfo,
                               IImportListExclusionService importListExclusionService,
                               ISeriesBookLinkService seriesBookLinkService,
                               ISeriesService seriesService,
                               IProvideAuthorInfo authorInfo,
                               IBuildFileNames filenameBuilder,
                               IMonitoringService monitoringService,
                               IEditionService editionService,
                               IEditionSelector editionSelector,
                               IEditionMetadataProfileFilter editionMetadataProfileFilter,
                               IMetadataProfileService metadataProfileService,
                               Logger logger,
                               ITalearrAudibleSourceSettings talearrAudibleSettings = null,
                               ITalearrSourcePayloads talearrSource = null,
                               IManageCommandQueue commandQueue = null)
        {
            _commandQueue = commandQueue;
            _talearrAudibleSettings = talearrAudibleSettings;
            _talearrSource = talearrSource;
            _authorService = authorService;
            _authorLibraryService = authorLibraryService;
            _bookService = bookService;
            _bookMonitoredService = bookMonitoredService;
            _bookAddedService = bookAddedService;
            _bookInfo = bookInfo;
            _importListExclusionService = importListExclusionService;
            _seriesBookLinkService = seriesBookLinkService;
            _seriesService = seriesService;
            _authorInfo = authorInfo;
            _filenameBuilder = filenameBuilder;
            _monitoringService = monitoringService;
            _editionService = editionService;
            _editionSelector = editionSelector;
            _editionMetadataProfileFilter = editionMetadataProfileFilter;
            _metadataProfileService = metadataProfileService;
            _logger = logger;
        }

        public async Task<Book> AddBook(Book book, bool doRefresh = true)
        {
            _logger.Debug("Adding book {0} with provider IDs - HC: {1}, GR-work: {2}, edition: {3}",
                book.Title,
                book.HardcoverBookId,
                book.GoodreadsWorkId,
                BookEditionIdentity.GetGoodreadsEditionProviderId(book, _logger, "AddBookService.AddBook"));
            
            // DEBUG: Log monitoring mode
                _logger.Debug("[SPECIFIC-BOOK-DEBUG] AddBook called for '{0}' with Monitor mode: {1}",
                    book.Title, book.Author?.AddOptions?.Monitor);
                _logger.Debug("[SPECIFIC-BOOK-DEBUG] MediaType: {0}, Author: {1}",
                    book.MediaType, book.Author?.Name ?? "NULL");

            // we allow adding extra editions, so check if the book already exists
            Book dbBook = null;
            var requestedEditionProviderIdsForAdd = GetRequestedEditionProviderIdsFromPayload(book?.Editions);

            // Canonicalize inbound provider IDs so legacy search/add payloads cannot recreate malformed rows.
                if (!string.IsNullOrEmpty(book.HardcoverBookId))
                {
                    dbBook = _bookService.FindByProviderId("hc", ProviderIdHelper.Canonicalize(book.HardcoverBookId, "hc"), book.MediaType);
                }

                if (dbBook == null && !string.IsNullOrEmpty(book.GoodreadsWorkId))
                {
                    dbBook = _bookService.FindByProviderId("gr", ProviderIdHelper.Canonicalize(book.GoodreadsWorkId, "gr"), book.MediaType);
                }

                if (dbBook == null && BookEditionIdentity.GetGoodreadsEditionProviderId(book, _logger, "AddBookService.AddBook.Lookup") is string goodreadsEditionId &&
                    !string.IsNullOrEmpty(goodreadsEditionId))
                {
                    dbBook = _bookService.FindByProviderId("gr", goodreadsEditionId, book.MediaType);
                }

                if (dbBook == null && !string.IsNullOrEmpty(book.OpenLibraryWorkId))
                {
                    dbBook = _bookService.FindByProviderId("ol", ProviderIdHelper.Canonicalize(book.OpenLibraryWorkId, "ol"), book.MediaType);
                }

            if (dbBook == null && BookEditionIdentity.GetGoogleBooksEditionId(book, _logger, "AddBookService.AddBook.Lookup") is string googleBooksEditionId &&
                !string.IsNullOrEmpty(googleBooksEditionId))
            {
                dbBook = _bookService.FindByProviderId("gb", googleBooksEditionId, book.MediaType);
            }

            if (dbBook == null)
            {
                return await RequestBookThroughAuthorCatalog(book);
            }

            book.UseDbFieldsFrom(dbBook);

            // Some clients post IDs-only payloads even when the book already exists locally.
            // Ensure we never Upsert NULL Title/Edition titles.
            book.Title ??= dbBook.Title;

            if (HasMissingOrEmptyEditionMetadata(book.Editions))
            {
                book.Editions = _editionService.GetEditionsByBook(dbBook.Id) ?? new List<Edition>();

                if (book.Editions.Any())
                {
                    var selected = SelectPreferredEditionForAdd(book, book.Editions, requestedEditionProviderIdsForAdd);
                    var selectedIndex = GetSelectedRetainedEditionIndex(book.Editions, selected);
                    for (var i = 0; i < book.Editions.Count; i++)
                    {
                        book.Editions[i].Monitored = i == selectedIndex;
                    }
                }
            }

            RemoveMatchingImportListExclusions(book);

            // Note it's a manual addition so it's not deleted on next refresh
            book.AddOptions.AddType = BookAddType.Manual;
            if (book.Added == default(DateTime) || book.Added < new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc))
            {
                book.Added = DateTime.UtcNow;
            }

            // ManualAdd on editions is respected as-is from the caller.
            // API clients (Seer) send manualAdd: false for book-level adds.
            // The Chaptarr UI sends manualAdd: true only when the user pins a specific edition/narrator.

            // Try to find author by provider IDs
            Author dbAuthor = FindExistingAuthorForAdd(book);

            if (dbAuthor == null)
            {
                return await RequestBookThroughAuthorCatalog(book);
            }

                // CRITICAL: Capture monitoring intent BEFORE replacing Author object
                var monitorMode = book.Author?.AddOptions?.Monitor;
                var bookMediaType = book.MediaType;
                var isSpecificBookIntentForExistingAuthor =
                    monitorMode == MonitorTypes.SpecificBook;
                var isAllBooksIntentForExistingAuthor =
                    monitorMode == MonitorTypes.All;
                
                _logger.Debug("[SPECIFIC-BOOK-FIX] Captured monitoring intent BEFORE replacing Author: Monitor={0}, MediaType={1}",
                    monitorMode, bookMediaType);

                // If the author already exists, progressively fill missing per-media-type settings (without overwriting).
                // This is important for Seerr/Readarr clients that send a single profile/rootFolderPath.
                var requestedAuthorSettings = book.Author;
                if (requestedAuthorSettings != null && dbAuthor != null)
                {
                    // Fill audiobook settings (including its root folder path) if missing.
                    if (requestedAuthorSettings.AudiobookQualityProfileId.HasValue &&
                        !string.IsNullOrWhiteSpace(requestedAuthorSettings.AudiobookRootFolderPath))
                    {
                        dbAuthor = _authorService.UpdateAuthorProgressiveSettings(
                            dbAuthor,
                            requestedAuthorSettings.AudiobookQualityProfileId,
                            requestedAuthorSettings.AudiobookMetadataProfileId,
                            requestedAuthorSettings.AudiobookMonitored,
                            requestedAuthorSettings.AudiobookMonitorNewItems,
                            null,
                            null,
                            null,
                            null,
                            requestedAuthorSettings.AudiobookRootFolderPath);
                    }

                    // Fill ebook settings (including its root folder path) if missing.
                    if (requestedAuthorSettings.EbookQualityProfileId.HasValue &&
                        !string.IsNullOrWhiteSpace(requestedAuthorSettings.EbookRootFolderPath))
                    {
                        dbAuthor = _authorService.UpdateAuthorProgressiveSettings(
                            dbAuthor,
                            null,
                            null,
                            null,
                            null,
                            requestedAuthorSettings.EbookQualityProfileId,
                            requestedAuthorSettings.EbookMetadataProfileId,
                            requestedAuthorSettings.EbookMonitored,
                            requestedAuthorSettings.EbookMonitorNewItems,
                            requestedAuthorSettings.EbookRootFolderPath);
                    }
                }

                book.Author = dbAuthor;
                book.AuthorId = dbAuthor.Id;

                // Per requirements: a missing per-media-type metadata profile means that media type is disabled.
                // Block manual book adds for disabled media types (UI/add/import list parity).
                if (bookMediaType == BookMediaType.Audiobook)
                {
                    var profileId = dbAuthor?.AudiobookMetadataProfileId;
                    if (!profileId.HasValue || profileId.Value <= 0 || !_metadataProfileService.Exists(profileId.Value))
                    {
                        throw new ValidationException(new[]
                        {
                            new ValidationFailure("AudiobookMetadataProfileId",
                                "Audiobook metadata profile is not set for this author (audiobooks are disabled). Set an audiobook metadata profile to add audiobook books.")
                        });
                    }
                }
                else if (bookMediaType == BookMediaType.Ebook)
                {
                    var profileId = dbAuthor?.EbookMetadataProfileId;
                    if (!profileId.HasValue || profileId.Value <= 0 || !_metadataProfileService.Exists(profileId.Value))
                    {
                        throw new ValidationException(new[]
                        {
                            new ValidationFailure("EbookMetadataProfileId",
                                "Ebook metadata profile is not set for this author (ebooks are disabled). Set an ebook metadata profile to add ebook books.")
                        });
                    }
                }
                
                if (book.AddOptions?.SearchForNewBook == true ||
                    isSpecificBookIntentForExistingAuthor ||
                    isAllBooksIntentForExistingAuthor)
                {
                    dbAuthor = EnsureMediaTypeMonitoringForRequestedBook(dbAuthor, bookMediaType);
                    book.Author = dbAuthor;
                    book.AuthorId = dbAuthor.Id;
                    book.SetMonitored(true);
                    book.Monitored = true;
                }

                // Handle "None, except this one book" when author already exists
                // Using CAPTURED monitorMode instead of book.Author.AddOptions which is now NULL
                    if (isSpecificBookIntentForExistingAuthor)
                    {
                    _logger.Debug("[SPECIFIC-BOOK-FIX] Setting monitoring for specific book '{0}' of media type {1} (existing author)",
                        book.Title, bookMediaType);
                
                if (bookMediaType == BookMediaType.Audiobook)
                {
                    book.AudiobookMonitored = true;
                    book.EbookMonitored = false;
                }
                else if (bookMediaType == BookMediaType.Ebook)
                {
                    book.EbookMonitored = true;
                    book.AudiobookMonitored = false;
                }
            }
            else
            {
                _logger.Debug("[SPECIFIC-BOOK-FIX] Not SpecificBook mode ({0}), using default monitoring", monitorMode);
                    // Use default monitoring from the existing author
                    // Books inherit monitoring from author settings
                }
                
                // Keep legacy Monitored field consistent
                book.Monitored = book.AudiobookMonitored || book.EbookMonitored;
            
            ApplyEditionRetentionForAdd(book, requestedEditionProviderIdsForAdd);

            // Persist the book to the database (editions will be available in DB now)
            _bookService.AddBook(book, doRefresh);

            if (isAllBooksIntentForExistingAuthor)
            {
                _bookMonitoredService.SetBookMonitoredStatus(dbAuthor, new MonitoringOptions
                {
                    Monitor = MonitorTypes.All,
                    MediaType = bookMediaType
                });
            }

            // Fallback: if this book was not imported with the author, ensure a best edition is monitored
            try
            {
                EnsureAutoSelectedEdition(book);
            }
            catch (ValidationException)
            {
                throw;
            }
            catch (Exception ex)
            {
                _logger.Warn(ex, "[EDITION-SELECT] Failed to auto-select monitored edition for '{0}'", book.Title);
            }

            // Handle series links if they exist
            if (book.SeriesLinks != null && book.SeriesLinks.Any())
            {
                _logger.Trace("[SERIES-DEBUG] Processing {0} series links for book '{1}'", book.SeriesLinks.Count, book.Title);

                // Debug: Log what's in each SeriesLink
                for (int i = 0; i < book.SeriesLinks.Count; i++)
                {
                    var link = book.SeriesLinks[i];
                    if (link.Series?.Value != null)
                    {
                        var series = link.Series.Value;
                        _logger.Trace("[SERIES-DEBUG] SeriesLink[{0}]: Title='{1}', DatabaseId={2}, HardcoverId='{3}', GoodreadsId='{4}', Position={5}",
                            i, series.Title, series.Id, series.HardcoverSeriesId, series.GoodreadsSeriesId, link.Position);
                    }
                    else
                    {
                        _logger.Trace("[SERIES-DEBUG] SeriesLink[{0}]: Series.Value is NULL", i);
                    }
                }

                var linksToInsert = new List<SeriesBookLink>();

                foreach (var link in book.SeriesLinks)
                {
                    if (link.Series?.Value != null)
                    {
                        var series = link.Series.Value;

                        // Use database ID directly - no need for complex provider ID lookups
                        if (series.Id > 0)
                        {
                            _logger.Trace("[SERIES-DEBUG] Using database ID {0} for series '{1}'", series.Id, series.Title);

                            link.BookId = book.Id;
                            link.SeriesId = series.Id;
                            linksToInsert.Add(link);
                        }
                        else
                        {
                            _logger.Trace("[SERIES-DEBUG] Series '{0}' has invalid database ID: {1}, skipping link", series.Title, series.Id);
                        }
                    }
                    else
                    {
                        _logger.Trace("[SERIES-DEBUG] SeriesLink has null Series.Value for book '{0}', skipping", book.Title);
                    }
                }

                if (linksToInsert.Any())
                {
                    _logger.Trace("[SERIES-DEBUG] Inserting {0} series-book links for '{1}'", linksToInsert.Count, book.Title);

                    // Debug: Log each link being inserted
                    foreach (var linkToInsert in linksToInsert)
                    {
                        _logger.Trace("[SERIES-DEBUG] Creating SeriesBookLink: BookId={0} -> SeriesId={1}, Position={2}",
                            linkToInsert.BookId, linkToInsert.SeriesId, linkToInsert.Position);
                    }

                    _seriesBookLinkService.InsertMany(linksToInsert);
                    _logger.Trace("[SERIES-DEBUG] Successfully inserted {0} SeriesBookLink records", linksToInsert.Count);
                }
                else
                {
                    _logger.Trace("[SERIES-DEBUG] NO SeriesBookLinks to insert for book '{0}' - linksToInsert was empty", book.Title);
                }
            }

            return book;
        }

        private Author EnsureMediaTypeMonitoringForRequestedBook(Author author, BookMediaType mediaType)
        {
            var mediaTypeName = mediaType == BookMediaType.Audiobook ? "audiobook" : "ebook";
            _authorService.EnsureMediaTypeMonitoring(author.Id, mediaTypeName);
            return _authorService.GetAuthor(author.Id) ?? author;
        }

        private async Task<Book> RequestBookThroughAuthorCatalog(Book requestedBook)
        {
            FillLibraryAuthorProviderIds(requestedBook, _authorService, _logger);

            var workProviderId = ResolveRequestedWorkProviderId(requestedBook);
            if (string.IsNullOrWhiteSpace(workProviderId))
            {
                throw new ValidationException(new[]
                {
                    new ValidationFailure("ForeignBookId", "Cannot add book: the selected result does not contain a stable work-level provider ID.")
                });
            }

            var authorProviderId = GetAuthorProviderId(requestedBook.Author);
            if (string.IsNullOrWhiteSpace(authorProviderId))
            {
                throw new ValidationException(new[]
                {
                    new ValidationFailure("Author", "Cannot add book: the selected result does not contain an author provider ID.")
                });
            }

            // Talearr: an audiobook only Audible lists (az:{ASIN}, from the add search) joins its
            // Hardcover author's catalog: it is kept there, so the author's payload has it now and
            // on every refresh (TalearrAudibleMerge).
            var talearrAudibleAsin = TalearrAudibleBookRequests.Asin(workProviderId);
            if (talearrAudibleAsin != null)
            {
                if (!authorProviderId.StartsWith("hc:", StringComparison.OrdinalIgnoreCase))
                {
                    throw new ValidationException(new[]
                    {
                        new ValidationFailure("Author", "Cannot add book: an Audible audiobook is added to its author on Hardcover, and none was found.")
                    });
                }

                _talearrAudibleSettings.KeepBook(authorProviderId, talearrAudibleAsin);
            }

            try
            {
                var added = await RequestBookThroughAuthorCatalog(requestedBook, workProviderId, authorProviderId);

                // The add stores the book; its series place comes with the author's next refresh,
                // so run that now.
                if (talearrAudibleAsin != null && added?.AuthorId > 0)
                {
                    _commandQueue?.Push(new RefreshAuthorCommand(added.AuthorId, refreshMetadata: true, rescanFolders: false));
                }

                return added;
            }
            catch (Exception ex) when (talearrAudibleAsin != null && ex is not PendingBookRequestException)
            {
                _talearrAudibleSettings.ForgetBook(talearrAudibleAsin);
                throw;
            }
        }

        private async Task<Book> RequestBookThroughAuthorCatalog(Book requestedBook, string workProviderId, string authorProviderId)
        {
            var mediaType = requestedBook.MediaType;
            var searchRequested = requestedBook.AddOptions?.SearchForNewBook == true;
            var requestedIds = new List<string> { workProviderId };

            // An explicit add reverses a matching import-list exclusion before the
            // authoritative author blob is normalized. Waiting until after import
            // would let the exclusion remove the requested work and strand the
            // pending request forever.
            RemoveMatchingImportListExclusions(requestedBook);

            var config = BuildRequestedBookMonitoringConfig(requestedBook, requestedIds, searchRequested);

            // Talearr: an author already in the library keeps its own root folder (#27).
            TalearrExistingAuthorRootFolders.Apply(config, FindLibraryAuthor(authorProviderId), mediaType);

            var author = await _authorLibraryService.AddAuthorAsync(authorProviderId, config);
            if (author?.Id < 0)
            {
                throw new PendingBookRequestException(-author.Id);
            }

            if (author == null || author.Id <= 0)
            {
                throw new InvalidOperationException($"Unable to import author {authorProviderId} for requested work {workProviderId}.");
            }

            var localBook = ResolveLocalRequestedBook(author.Id, workProviderId, mediaType, requestedBook.Title);
            if (localBook == null)
            {
                // AddAuthorAsync queues this shape when the authoritative author blob does not yet
                // contain the requested work. Reaching here means that contract was broken.
                throw new InvalidOperationException($"Requested work {workProviderId} was not found after importing author {authorProviderId}.");
            }

            author = EnsureMediaTypeMonitoringForRequestedBook(author, mediaType);
            localBook.Author = author;
            localBook.SetMonitored(true);
            localBook.Monitored = true;
            _bookService.UpdateBook(localBook);

            if (searchRequested)
            {
                localBook.AddOptions ??= new AddBookOptions();
                localBook.AddOptions.AddType = BookAddType.Manual;
                localBook.AddOptions.SearchForNewBook = true;
                _bookService.SetAddOptions(new[] { localBook });
                _bookAddedService.SearchForRecentlyAdded(author.Id);
            }

            RemoveMatchingImportListExclusions(localBook);

            return localBook;
        }

        private void RemoveMatchingImportListExclusions(Book book)
        {
            var matchingExclusions = _importListExclusionService.FindByForeignId(ImportListExclusionBookMatcher.GetLookupIds(book));
            var oppositeMediaType = ImportListExclusionBookMatcher.GetOppositeMediaType(book.MediaType);

            foreach (var exclusion in matchingExclusions)
            {
                if (exclusion.MediaType == book.MediaType)
                {
                    _importListExclusionService.Delete(exclusion.Id);
                    continue;
                }

                if (!exclusion.MediaType.HasValue)
                {
                    exclusion.MediaType = oppositeMediaType;
                    _importListExclusionService.Update(exclusion);
                }
            }

            if (book.Author != null && !string.IsNullOrEmpty(book.Author.HardcoverAuthorId))
            {
                _importListExclusionService.Delete(book.Author.HardcoverAuthorId);
            }
        }

        private static Dictionary<string, string> BuildFallbackWorkTitles(List<string> requestedIds, string title)
        {
            if (requestedIds == null || string.IsNullOrWhiteSpace(title))
            {
                return null;
            }

            var titles = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var id in requestedIds.Where(id => !string.IsNullOrWhiteSpace(id)))
            {
                titles[id.Trim()] = title;
            }

            return titles.Count > 0 ? titles : null;
        }

        private Author FindLibraryAuthor(string authorProviderId)
        {
            var (provider, id) = TalearrExistingAuthorRootFolders.SplitProviderId(authorProviderId);
            if (provider == null)
            {
                return null;
            }

            try
            {
                return _authorService.FindByProviderId(provider, id);
            }
            catch (Exception ex)
            {
                _logger.Debug(ex, "Could not look up author {0} before adding a book", authorProviderId);
                return null;
            }
        }

        internal static MonitoringConfig BuildRequestedBookMonitoringConfig(Book book, List<string> requestedIds, bool searchRequested)
        {
            var author = book.Author ?? new Author();
            var mediaType = book.MediaType;
            var isAudiobook = mediaType == BookMediaType.Audiobook;
            var isSpecificBook = author.AddOptions?.Monitor == MonitorTypes.SpecificBook;
            var initialMonitorMode = author.AddOptions?.Monitor == MonitorTypes.All
                ? MonitorTypes.All
                : MonitorTypes.SpecificBook;

            // Talearr: unless the request says otherwise, a single-book add keeps future releases unmonitored.
            return TalearrAddMonitoringDefaults.ForSingleBook(new MonitoringConfig
            {
                IsManualAddition = true,
                AuthorName = author.Name,
                CreateAudiobook = isAudiobook,
                CreateEbook = !isAudiobook,
                AudiobookMonitored = isAudiobook ? true : author.AudiobookMonitored,
                AudiobookMonitorNewItems = author.AudiobookMonitorNewItems,
                AudiobookMonitorExistingMode = isAudiobook && requestedIds?.Any() == true
                    ? initialMonitorMode
                    : null,
                EbookMonitored = !isAudiobook ? true : author.EbookMonitored,
                EbookMonitorNewItems = author.EbookMonitorNewItems,
                EbookMonitorExistingMode = !isAudiobook && requestedIds?.Any() == true
                    ? initialMonitorMode
                    : null,
                AudiobookQualityProfileId = author.AudiobookQualityProfileId,
                EbookQualityProfileId = author.EbookQualityProfileId,
                AudiobookMetadataProfileId = author.AudiobookMetadataProfileId,
                EbookMetadataProfileId = author.EbookMetadataProfileId,
                AudiobookRootFolderPath = author.AudiobookRootFolderPath,
                EbookRootFolderPath = author.EbookRootFolderPath,
                AudiobookTags = author.AudiobookTags,
                EbookTags = author.EbookTags,
                Tags = author.Tags,
                QueueIfUnavailable = true,
                MonitorMode = isSpecificBook ? MonitorTypes.SpecificBook : author.AddOptions?.Monitor,
                SpecificBookProviderIds = new HashSet<string>(requestedIds, StringComparer.OrdinalIgnoreCase),
                SpecificBookMediaType = mediaType,
                AudiobookBooksToMonitor = isAudiobook ? requestedIds : null,
                EbookBooksToMonitor = isAudiobook ? null : requestedIds,
                AudiobookBooksToSearch = isAudiobook && searchRequested ? requestedIds : null,
                EbookBooksToSearch = !isAudiobook && searchRequested ? requestedIds : null,

                // Talearr: an explicit single-book add may use the Open Library fallback during
                // an outage; the title lets it find the same work there.
                AllowMetadataFallback = true,
                MetadataFallbackWorkTitles = BuildFallbackWorkTitles(requestedIds, book.Title),

                // Talearr: a new author added for this request keeps only its requested and owned
                // books (docs/TALEARR_TRACKED_AUTHORS.md). addOptions.monitor = "all" asks for the
                // whole catalog, so that author stays Full.
                TalearrTrackedCatalog = author.AddOptions?.Monitor != MonitorTypes.All
            }, mediaType);
        }

        private Book ResolveLocalRequestedBook(int authorId, string workProviderId, BookMediaType mediaType, string requestedTitle = null)
        {
            var separator = workProviderId.IndexOf(':');
            if (separator <= 0)
            {
                return null;
            }

            // Talearr: an Audible audiobook (az:{ASIN}) has no work id; find it by its ASIN.
            var talearrAudibleAsin = TalearrAudibleBookRequests.Asin(workProviderId);
            if (talearrAudibleAsin != null)
            {
                return TalearrAudibleBookRequests.FindBook(_bookService.GetBooksByAuthor(authorId), talearrAudibleAsin, mediaType, TalearrAudibleBookRequests.EditionsOfAuthor(authorId, _editionService));
            }

            var matches = _bookService.FindAllByWorkProviderId(
                    workProviderId.Substring(0, separator),
                    ProviderIdHelper.StripPrefix(workProviderId),
                    mediaType)
                .Where(book => book.AuthorId == authorId)
                .GroupBy(book => book.Id)
                .Select(group => group.First())
                .ToList();

            if (matches.Count > 1)
            {
                // Talearr: duplicate rows of the same stored work (same work ids and title) are a
                // duplicate pass, not distinct works; use one instead of failing the add.
                var talearrPick = TalearrDuplicateBooks.PickRequestedBook(matches);
                if (talearrPick != null)
                {
                    _logger.Warn("Talearr: requested work {0} has {1} local {2} rows ({3}) for the same work; using {4}. The duplicates can be removed with the Talearr duplicate cleanup.",
                        workProviderId, matches.Count, mediaType, string.Join(", ", matches.Select(m => m.Id)), talearrPick.Id);
                    return talearrPick;
                }

                throw new InvalidOperationException($"Requested work {workProviderId} resolves to multiple local {mediaType} books.");
            }

            // Talearr: a Goodreads id in a Hardcover catalog is found by the work's title.
            if (matches.Count == 0 && _talearrSource?.IsActive == true && TalearrForeignWorkMatch.IsForeignWorkId(workProviderId))
            {
                return TalearrForeignWorkMatch.PickSameTitle(_bookService.GetBooksByAuthor(authorId), requestedTitle, mediaType);
            }

            return matches.SingleOrDefault();
        }

        private string ResolveRequestedWorkProviderId(Book book)
        {
            foreach (var providerId in BookEditionIdentity.GetCanonicalWorkProviderIds(book)
                         .Concat(book?.RemoteProviderIds ?? Enumerable.Empty<string>()))
            {
                var normalized = TryCanonicalizeWorkId(providerId);
                if (!string.IsNullOrWhiteSpace(normalized))
                {
                    return normalized;
                }
            }

            // Talearr: an audiobook only Audible lists, picked from the add search, is requested by
            // its ASIN; Talearr's metadata source adds it to the author (see RequestBookThroughAuthorCatalog).
            if (_talearrSource?.IsActive == true && _talearrAudibleSettings != null &&
                !string.IsNullOrWhiteSpace(book?.Author?.HardcoverAuthorId) &&
                TalearrAudibleBookRequests.RequestedAsin(book) is string talearrAsin)
            {
                return "az:" + talearrAsin;
            }

            var editionProviderId = BookEditionIdentity.GetCanonicalEditionProviderIds(book, _logger, "AddBookService.ResolveRequestedWork")
                .FirstOrDefault();
            if (string.IsNullOrWhiteSpace(editionProviderId))
            {
                return null;
            }

            var resolvedBook = _bookInfo.GetEditionInfo(editionProviderId, book.MediaType)?.Item2;
            return BookEditionIdentity.GetCanonicalWorkProviderIds(resolvedBook)
                .Concat(resolvedBook?.RemoteProviderIds ?? Enumerable.Empty<string>())
                .Select(providerId => TryCanonicalizeWorkId(providerId))
                .FirstOrDefault(providerId => !string.IsNullOrWhiteSpace(providerId));
        }

        // Talearr #10: an add can name a library author (Author.Id) without that author's provider
        // ids, as an Audible result does. The library author's ids are the ones that count, so an
        // Audible-only audiobook still joins its Hardcover author.
        internal static void FillLibraryAuthorProviderIds(Book book, IAuthorService authorService, Logger logger)
        {
            var author = book?.Author;
            if (author == null || author.Id <= 0 || !string.IsNullOrWhiteSpace(author.HardcoverAuthorId))
            {
                return;
            }

            Author libraryAuthor;
            try
            {
                libraryAuthor = authorService.GetAuthor(author.Id);
            }
            catch (ModelNotFoundException)
            {
                return;
            }

            if (string.IsNullOrWhiteSpace(libraryAuthor?.HardcoverAuthorId))
            {
                return;
            }

            logger.Debug("[AddBook] Using library author {0} ({1}) for '{2}'", libraryAuthor.Name, libraryAuthor.HardcoverAuthorId, book.Title);
            author.HardcoverAuthorId = libraryAuthor.HardcoverAuthorId;
        }

        private static string GetAuthorProviderId(Author author)
        {
            if (author == null)
            {
                return null;
            }

            foreach (var (providerId, prefix) in new[]
                     {
                         (author.HardcoverAuthorId, "hc"),
                         (author.GoodreadsAuthorId, "gr"),
                         (author.OpenLibraryAuthorId, "ol"),
                         (author.AudnexusAuthorId, "az")
                     })
            {
                if (string.IsNullOrWhiteSpace(providerId))
                {
                    continue;
                }

                try
                {
                    return ProviderIdHelper.Canonicalize(providerId, prefix);
                }
                catch
                {
                    // Try the next provider identity carried by the search result.
                }
            }

            return null;
        }

        private void EnsureAutoSelectedEdition(Book book)
        {
            if (book == null)
            {
                return;
            }

            var dbEditions = _editionService.GetEditionsByBook(book.Id) ?? new List<Edition>();
            var hasMonitored = dbEditions.Any(e => e.Monitored);
            var anyEditionRequested = (book.Editions == null || !book.Editions.Any() || book.Editions.All(e => string.IsNullOrWhiteSpace(e.ForeignEditionId))) || book.AnyEditionOk;

            if (hasMonitored || !anyEditionRequested)
            {
                return;
            }

            var author = book.Author ?? _authorService.GetAuthor(book.AuthorId);
            var metadataProfile = ResolveMetadataProfile(author, book.MediaType);
            var filteredEditions = _editionMetadataProfileFilter.Apply(dbEditions, metadataProfile);
            var retainedSelection = _editionSelector.SelectRetainedEditions(
                book.MediaType,
                filteredEditions);

            var candidateEditions = retainedSelection?.RetainedEditions?.ToList() ?? filteredEditions;
            var best = _editionSelector.SelectBestEdition(candidateEditions, book.MediaType);
            if (best != null)
            {
                _logger.Debug("[EDITION-SELECT] Auto-selected edition '{0}' (ID:{1}) for '{2}' (mediaType={3})", best.Title, best.Id, book.Title, book.MediaType);
                _editionService.SetMonitored(best, false);

                if (best.ForeignEditionId.IsNotNullOrWhiteSpace() &&
                    !string.Equals(book.ForeignEditionId, best.ForeignEditionId, StringComparison.OrdinalIgnoreCase))
                {
                    book.ForeignEditionId = best.ForeignEditionId;
                    _bookService.UpdateBook(book);
                }

                return;
            }

            var mediaTypeLabel = book.MediaType == BookMediaType.Audiobook ? "audiobook" : "ebook";
            throw new ValidationException(new List<ValidationFailure>
            {
                new ValidationFailure("Edition", $"No {mediaTypeLabel} edition available for this book")
            });
        }

        private MetadataProfile ResolveMetadataProfile(Author author, BookMediaType mediaType)
        {
            int? profileId = mediaType switch
            {
                BookMediaType.Audiobook => author?.AudiobookMetadataProfileId,
                BookMediaType.Ebook => author?.EbookMetadataProfileId,
                _ => null
            };

            if (!profileId.HasValue || !_metadataProfileService.Exists(profileId.Value))
            {
                return null;
            }

            return _metadataProfileService.Get(profileId.Value);
        }

        private Edition SelectPreferredEditionForAdd(Book book, IEnumerable<Edition> editions, IReadOnlyCollection<string> requestedEditionProviderIds)
        {
            var mediaType = book?.MediaType ?? BookMediaType.Audiobook;
            var candidateEditions = SelectRetainedEditionsForAdd(book, editions);

            if (!candidateEditions.Any())
            {
                return null;
            }

            return SelectRequestedEditionForAdd(candidateEditions, requestedEditionProviderIds, mediaType)
                   ?? _editionSelector.SelectBestEdition(candidateEditions, mediaType);
        }

        private List<Edition> SelectRetainedEditionsForAdd(Book book, IEnumerable<Edition> editions)
        {
            var editionList = (editions ?? Enumerable.Empty<Edition>())
                .Where(e => e != null)
                .ToList();
            var mediaType = book?.MediaType ?? BookMediaType.Audiobook;

            if (!editionList.Any())
            {
                return new List<Edition>();
            }

            var author = ResolveAuthorForAddFiltering(book, mediaType);
            var metadataProfile = ResolveMetadataProfile(author, mediaType);
            var filteredEditions = _editionMetadataProfileFilter.Apply(editionList, metadataProfile);

            var retainedSelection = _editionSelector.SelectRetainedEditions(
                mediaType,
                filteredEditions);

            return retainedSelection?.RetainedEditions?.Where(e => e != null).ToList() ?? filteredEditions;
        }

        private Author ResolveAuthorForAddFiltering(Book book, BookMediaType mediaType)
        {
            var author = book?.Author;
            if (ResolveMetadataProfile(author, mediaType) != null)
            {
                return author;
            }

            return FindExistingAuthorForAdd(book) ?? author;
        }

        private Author FindExistingAuthorForAdd(Book book)
        {
            Author dbAuthor = null;
            var author = book?.Author;

            if (author?.Id > 0)
            {
                try
                {
                    dbAuthor = _authorService.GetAuthor(author.Id);
                }
                catch (ModelNotFoundException)
                {
                    // Fall back to provider IDs below.
                }
            }

            if (dbAuthor == null && (book?.AuthorId ?? 0) > 0 && book.AuthorId != (author?.Id ?? 0))
            {
                try
                {
                    dbAuthor = _authorService.GetAuthor(book.AuthorId);
                }
                catch (ModelNotFoundException)
                {
                    // Fall back to provider IDs below.
                }
            }

            if (author == null)
            {
                return dbAuthor;
            }

            if (dbAuthor == null && !string.IsNullOrEmpty(author.HardcoverAuthorId))
            {
                dbAuthor = _authorService.FindByProviderId("hc", author.HardcoverAuthorId);
            }

            if (dbAuthor == null && !string.IsNullOrEmpty(author.GoodreadsAuthorId))
            {
                dbAuthor = _authorService.FindByProviderId("gr", author.GoodreadsAuthorId);
            }

            if (dbAuthor == null && !string.IsNullOrEmpty(author.OpenLibraryAuthorId))
            {
                dbAuthor = _authorService.FindByProviderId("ol", author.OpenLibraryAuthorId);
            }

            if (dbAuthor == null && !string.IsNullOrEmpty(author.GoogleBooksAuthorId))
            {
                dbAuthor = _authorService.FindByProviderId("gb", author.GoogleBooksAuthorId);
            }

            if (dbAuthor == null && !string.IsNullOrEmpty(author.AudnexusAuthorId))
            {
                dbAuthor = _authorService.FindByProviderId("az", ProviderIdHelper.Normalize(author.AudnexusAuthorId, "az"));
            }

            return dbAuthor;
        }

        private Edition SelectRequestedEditionForAdd(List<Edition> retainedEditions, IReadOnlyCollection<string> requestedEditionProviderIds, BookMediaType mediaType)
        {
            if (requestedEditionProviderIds == null || !requestedEditionProviderIds.Any())
            {
                return null;
            }

            var requested = retainedEditions.FirstOrDefault(e =>
                requestedEditionProviderIds.Any(id => BookEditionIdentity.EditionMatchesProviderId(e, id)));

            if (requested == null)
            {
                return null;
            }

            var nativeFormat = mediaType == BookMediaType.Audiobook ? 2 : 3;
            if (requested.ReadingFormatId == nativeFormat || requested.ManualAdd)
            {
                return requested;
            }

            if (retainedEditions.Any(e => e.ReadingFormatId == nativeFormat))
            {
                _logger.Debug("Requested add edition matched retained edition '{0}' but was not honored because it is non-native for {1} and a native edition survived retention. Requested IDs: {2}",
                    requested.ForeignEditionId ?? requested.Id.ToString(),
                    mediaType,
                    string.Join(", ", requestedEditionProviderIds));
                return null;
            }

            return requested;
        }

        private void ApplyEditionRetentionForAdd(Book book, IReadOnlyCollection<string> requestedEditionProviderIds)
        {
            if (book?.Editions == null || !book.Editions.Any())
            {
                return;
            }

            var retainedEditions = SelectRetainedEditionsForAdd(book, book.Editions);
            var selectedEdition = SelectRequestedEditionForAdd(retainedEditions, requestedEditionProviderIds, book.MediaType)
                                  ?? _editionSelector.SelectBestEdition(retainedEditions, book.MediaType);

            if (!retainedEditions.Any() || selectedEdition == null)
            {
                var mediaTypeLabel = book.MediaType == BookMediaType.Audiobook ? "audiobook" : "ebook";
                throw new ValidationException(new List<ValidationFailure>
                {
                    new ValidationFailure("Edition", $"No {mediaTypeLabel} edition survived metadata profile filtering for this book.")
                });
            }

            var selectedIndex = GetSelectedRetainedEditionIndex(retainedEditions, selectedEdition);
            if (selectedIndex < 0)
            {
                throw new ValidationException(new List<ValidationFailure>
                {
                    new ValidationFailure("Edition", "Selected edition was not retained for this book.")
                });
            }

            for (var i = 0; i < retainedEditions.Count; i++)
            {
                var edition = retainedEditions[i];
                edition.Monitored = i == selectedIndex;
                edition.ManualAdd = edition.ManualAdd && edition.Monitored;
            }

            book.Editions = retainedEditions;
            if (selectedEdition.ForeignEditionId.IsNotNullOrWhiteSpace())
            {
                book.ForeignEditionId = selectedEdition.ForeignEditionId;
            }
        }

        private static int GetSelectedRetainedEditionIndex(IReadOnlyList<Edition> retainedEditions, Edition selectedEdition)
        {
            if (retainedEditions == null || selectedEdition == null)
            {
                return -1;
            }

            for (var i = 0; i < retainedEditions.Count; i++)
            {
                if (ReferenceEquals(retainedEditions[i], selectedEdition))
                {
                    return i;
                }
            }

            if (selectedEdition.Id > 0)
            {
                for (var i = 0; i < retainedEditions.Count; i++)
                {
                    if (retainedEditions[i]?.Id == selectedEdition.Id)
                    {
                        return i;
                    }
                }
            }

            return -1;
        }

        private static string TryCanonicalizeWorkId(string providerId, string expectedPrefix = null)
        {
            if (string.IsNullOrWhiteSpace(providerId))
            {
                return null;
            }

            var prefixes = !string.IsNullOrWhiteSpace(expectedPrefix)
                ? new[] { expectedPrefix }
                : new[] { "hc", "gr", "ol" };

            foreach (var prefix in prefixes)
            {
                try
                {
                    var canonical = ProviderIdHelper.Canonicalize(providerId.Trim(), prefix);
                    var raw = ProviderIdHelper.StripPrefix(canonical);
                    if (prefix == "hc" && (!raw.All(char.IsDigit) || raw.Contains(":")))
                    {
                        return null;
                    }

                    return canonical;
                }
                catch
                {
                    // Try the next work-level provider prefix.
                }
            }

            return null;
        }

        private IReadOnlyCollection<string> GetRequestedEditionProviderIdsFromPayload(IEnumerable<Edition> editions)
        {
            var requested = editions?
                .Where(e => e != null && e.Monitored)
                .OrderBy(e => e.Id)
                .FirstOrDefault();

            return BookEditionIdentity.GetEditionProviderIds(requested);
        }

        private static bool HasMissingOrEmptyEditionMetadata(IEnumerable<Edition> editions)
        {
            if (editions == null)
            {
                return true;
            }

            var materialized = editions.ToList();
            if (!materialized.Any())
            {
                return true;
            }

            return materialized.Any(e =>
                e == null ||
                string.IsNullOrWhiteSpace(e.Title) ||
                !e.ReadingFormatId.HasValue);
        }

        public async Task<List<Book>> AddBooks(List<Book> books, bool doRefresh = true)
        {
            var added = DateTime.UtcNow;
            var addedBooks = new List<Book>();

            foreach (var a in books)
            {
                a.Added = added;
                try
                {
                    addedBooks.Add(await AddBook(a, doRefresh));
                }
                catch (Exception ex)
                {
                    // Could be a bad id from an import list
                    var bookIdentifier = a.HardcoverBookId ??
                                         a.GoodreadsWorkId ??
                                         BookEditionIdentity.GetCanonicalEditionProviderIds(a, _logger, "AddBookService.AddBooks").FirstOrDefault() ??
                                         a.OpenLibraryWorkId ??
                                         a.Id.ToString() ??
                                         "Unknown";
                    _logger.Error(ex, "Failed to import id: {0} - {1}", bookIdentifier, a.Title);
                }
            }

            return addedBooks;
        }
            private string GetBookProviderId(Book book)
            {
                return BookEditionIdentity.GetCanonicalWorkProviderIds(book).FirstOrDefault()
                    ?? BookEditionIdentity.GetCanonicalEditionProviderIds(book, _logger, "AddBookService.GetBookProviderId").FirstOrDefault();
            }

            private IEnumerable<string> GetAllBookProviderIds(Book book)
            {
                var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

                foreach (var providerId in BookEditionIdentity.GetCanonicalWorkProviderIds(book)
                                                             .Concat(BookEditionIdentity.GetCanonicalEditionProviderIds(book, _logger, "AddBookService.GetAllBookProviderIds"))
                                                             .Concat(book?.RemoteProviderIds ?? Enumerable.Empty<string>()))
                {
                    if (!string.IsNullOrWhiteSpace(providerId) && seen.Add(providerId.Trim()))
                    {
                        yield return providerId.Trim();
                    }
                }
            }
    }
}
