using System;
using System.Collections.Generic;
using System.Linq;
using NLog;
using NzbDrone.Core.Books;
using NzbDrone.Core.Books.Events;
using NzbDrone.Core.MediaFiles;
using NzbDrone.Core.Messaging.Events;

namespace NzbDrone.Core.Talearr.Metadata.Source
{
    // Talearr #28: an Audible volume of several books used to be attached, as an audiobook
    // edition, to the first book it holds ("The Dead Man Volume 1" on "Face of Evil"). Now that
    // the volume is a book of its own (TalearrAudibleMerge.MarkBundles), a library that linked
    // files to the old edition has the listing twice: the old edition, kept because it has files,
    // and the volume's own. After an author refresh the files and the monitoring move to the
    // volume and the old edition is removed. Database only; nothing on disk changes.
    public class TalearrAudibleBundleRehome : IHandle<AuthorRefreshCompleteEvent>
    {
        private const string MediaType = "audiobook";

        private readonly IBookService _bookService;
        private readonly IEditionService _editionService;
        private readonly IMediaFileService _mediaFileService;
        private readonly Logger _logger;

        public TalearrAudibleBundleRehome(IBookService bookService, IEditionService editionService, IMediaFileService mediaFileService, Logger logger)
        {
            _bookService = bookService;
            _editionService = editionService;
            _mediaFileService = mediaFileService;
            _logger = logger;
        }

        public void Handle(AuthorRefreshCompleteEvent message)
        {
            var authorId = message?.Author?.Id ?? 0;
            if (authorId <= 0)
            {
                return;
            }

            try
            {
                Rehome(authorId);
            }
            catch (Exception ex)
            {
                _logger.Warn(ex, "Talearr: could not move an Audible volume's files to its own book for author {0}", authorId);
            }
        }

        private void Rehome(int authorId)
        {
            var books = (_bookService.GetBooksByAuthorId(authorId) ?? new List<Book>())
                .Where(b => b != null && b.Id > 0 && b.MediaType == BookMediaType.Audiobook)
                .ToDictionary(b => b.Id);

            // The books only Audible lists: az:{ASIN}.
            var volumes = books.Values
                .Where(b => TalearrAudibleBookRequests.Asin(b.BaseBookId) != null && TalearrAudibleMerge.IsBookList(b.Subtitle))
                .ToList();
            if (volumes.Count == 0)
            {
                return;
            }

            var editions = _editionService.GetEditionsByBook(books.Keys.ToList()) ?? new List<Edition>();

            foreach (var volume in volumes)
            {
                var own = editions
                    .Where(e => e.BookId == volume.Id && OwnEdition(e, volume))
                    .OrderBy(e => e.Id)
                    .FirstOrDefault();
                if (own == null)
                {
                    continue;
                }

                var stale = editions
                    .Where(e => e.BookId != volume.Id &&
                                books.ContainsKey(e.BookId) &&
                                string.Equals(e.ForeignEditionId, own.ForeignEditionId, StringComparison.OrdinalIgnoreCase))
                    .ToList();

                foreach (var edition in stale)
                {
                    Move(edition, books[edition.BookId], own, volume, editions);
                }
            }
        }

        private static bool OwnEdition(Edition edition, Book volume)
        {
            return edition.ForeignEditionId != null &&
                   edition.ForeignEditionId.StartsWith(volume.BaseBookId, StringComparison.OrdinalIgnoreCase);
        }

        private void Move(Edition stale, Book home, Edition own, Book volume, List<Edition> editions)
        {
            var files = _mediaFileService.GetFilesByEdition(stale.Id) ?? new List<BookFile>();
            foreach (var file in files)
            {
                file.EditionId = own.Id;
                file.Edition = own;
            }

            if (files.Count > 0)
            {
                _mediaFileService.Update(files);
            }

            // The listing was what the book was wanted for: the volume takes the monitoring, and
            // the book it sat on keeps it only when it has files of its own.
            if (home.AudiobookMonitored)
            {
                _bookService.SetMonitoredForMediaType(new[] { volume.Id }, MediaType, true);

                var others = editions.Where(e => e.BookId == home.Id && e.Id != stale.Id).Select(e => e.Id).ToList();
                var homeHasFiles = others.Any(id => (_mediaFileService.GetFilesByEdition(id) ?? new List<BookFile>()).Count > 0);
                if (!homeHasFiles)
                {
                    _bookService.SetMonitoredForMediaType(new[] { home.Id }, MediaType, false);
                }
            }

            if (stale.Monitored && !own.Monitored)
            {
                _editionService.SetMonitored(own);
            }

            _editionService.DeleteMany(new List<Edition> { stale });
            editions.Remove(stale);

            _logger.Info("Talearr: '{0}' is its own book now; moved {1} file(s) and its edition from '{2}' (book row {3}) to book row {4}; nothing on disk changed",
                volume.Title,
                files.Count,
                home.Title,
                home.Id,
                volume.Id);
        }
    }
}
