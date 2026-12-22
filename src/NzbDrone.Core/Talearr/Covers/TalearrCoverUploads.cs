using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using NLog;
using NzbDrone.Common.Disk;
using NzbDrone.Common.EnvironmentInfo;
using NzbDrone.Common.Extensions;
using NzbDrone.Core.Books;
using NzbDrone.Core.Books.Events;
using NzbDrone.Core.Messaging.Events;

namespace NzbDrone.Core.Talearr.Covers
{
    public static class TalearrCoverUpload
    {
        public const string Prefix = "upload:";

        // 20 MB, well past any cover a camera or a store produces.
        public const int MaximumBytes = 20 * 1024 * 1024;

        public static bool IsUpload(string url)
        {
            return url != null && url.StartsWith(Prefix, StringComparison.Ordinal);
        }
    }

    public interface ITalearrCoverUploadStore
    {
        // Keeps the image and returns what is saved as the book's cover choice.
        string Save(int bookId, byte[] data);

        // The image behind a saved choice; null when the file is gone or was replaced.
        byte[] Read(string token);

        void Remove(int bookId);
    }

    // Talearr: cover images a user uploaded, one file per book in <config>/TalearrCovers. The
    // cover choice holds "upload:<book id>:<hash>" where a picked cover holds a link, so
    // every place that reads a cover choice gets the bytes from here and not from the web.
    public class TalearrCoverUploadStore : ITalearrCoverUploadStore, IHandle<BookDeletedEvent>
    {
        private readonly IDiskProvider _diskProvider;
        private readonly Logger _logger;
        private readonly string _folder;

        public TalearrCoverUploadStore(IAppFolderInfo appFolderInfo, IDiskProvider diskProvider, Logger logger)
        {
            _diskProvider = diskProvider;
            _logger = logger;
            _folder = Path.Combine(appFolderInfo.GetAppDataPath(), "TalearrCovers");
        }

        public string Save(int bookId, byte[] data)
        {
            _diskProvider.EnsureFolder(_folder);

            var path = PathOf(bookId);
            var temporaryPath = path + ".partial~";

            using (var stream = new MemoryStream(data))
            {
                _diskProvider.SaveStream(stream, temporaryPath);
            }

            _diskProvider.MoveFile(temporaryPath, path, true);

            return Token(bookId, data);
        }

        public byte[] Read(string token)
        {
            var parts = (token ?? string.Empty).Split(':');
            if (parts.Length != 3 || !TalearrCoverUpload.IsUpload(token) || !int.TryParse(parts[1], out var bookId))
            {
                return null;
            }

            try
            {
                var path = PathOf(bookId);
                if (!_diskProvider.FileExists(path))
                {
                    return null;
                }

                byte[] data;
                using (var stream = _diskProvider.OpenReadStream(path))
                using (var memory = new MemoryStream())
                {
                    stream.CopyTo(memory);
                    data = memory.ToArray();
                }

                // A token of an older upload does not get the newer image.
                return Token(bookId, data) == token ? data : null;
            }
            catch (Exception ex)
            {
                _logger.Warn(ex, "Talearr: could not read the uploaded cover of book {0}", bookId);
                return null;
            }
        }

        public void Remove(int bookId)
        {
            try
            {
                var path = PathOf(bookId);
                if (_diskProvider.FileExists(path))
                {
                    _diskProvider.DeleteFile(path);
                }
            }
            catch (Exception ex)
            {
                _logger.Debug(ex, "Talearr: could not remove the uploaded cover of book {0}", bookId);
            }
        }

        public void Handle(BookDeletedEvent message)
        {
            var ids = (message?.DeletedBooks ?? new List<Book>())
                .Append(message?.Book)
                .Where(b => b != null && b.Id > 0)
                .Select(b => b.Id)
                .Distinct();

            foreach (var id in ids)
            {
                Remove(id);
            }
        }

        private string PathOf(int bookId)
        {
            return Path.Combine(_folder, bookId + ".img");
        }

        private static string Token(int bookId, byte[] data)
        {
            var hash = Convert.ToHexString(SHA256.HashData(data)).Substring(0, 16).ToLowerInvariant();
            return $"{TalearrCoverUpload.Prefix}{bookId}:{hash}";
        }
    }
}
