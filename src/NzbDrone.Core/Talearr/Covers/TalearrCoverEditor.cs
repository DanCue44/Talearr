using System;
using NLog;
using NzbDrone.Core.Books;
using NzbDrone.Core.MediaCover;
using NzbDrone.Core.Messaging.Events;

namespace NzbDrone.Core.Talearr.Covers
{
    public interface ITalearrCoverEditor
    {
        // Null when the cover was saved, else why it was not.
        string Set(Book book, string url);

        // The same for an image file the user uploaded.
        string SetUpload(Book book, byte[] data);
        string Clear(Book book);
    }

    // Talearr: puts a picked cover in place, or goes back to the edition's own: the cover Talearr
    // shows, then the cover file next to the book when the root folder writes one.
    public class TalearrCoverEditor : ITalearrCoverEditor
    {
        public const int MinimumShortSide = 100;

        private readonly ITalearrCoverChoiceService _choices;
        private readonly ITalearrCoverUploadStore _uploads;
        private readonly IMapCoversToLocal _covers;
        private readonly IEventAggregator _eventAggregator;
        private readonly Logger _logger;

        public TalearrCoverEditor(ITalearrCoverChoiceService choices,
                                  ITalearrCoverUploadStore uploads,
                                  IMapCoversToLocal covers,
                                  IEventAggregator eventAggregator,
                                  Logger logger)
        {
            _choices = choices;
            _uploads = uploads;
            _covers = covers;
            _eventAggregator = eventAggregator;
            _logger = logger;
        }

        public string Set(Book book, string url)
        {
            var trimmed = url?.Trim();
            if (!Uri.TryCreate(trimmed, UriKind.Absolute, out var uri) || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
            {
                return "Enter a link that starts with http:// or https://";
            }

            // Looked at before it is saved, so a bad link never replaces a working cover.
            byte[] data;
            try
            {
                data = _covers.DownloadImage(trimmed);
            }
            catch (Exception ex)
            {
                _logger.Debug(ex, "Talearr: could not download the cover {0}", trimmed);
                return "That image could not be downloaded";
            }

            var problem = Check(data, trimmed, "That link is");
            if (problem != null)
            {
                return problem;
            }

            if (!_choices.Set(book.Id, trimmed))
            {
                return "The cover could not be saved";
            }

            _uploads.Remove(book.Id);
            Apply(book);
            return null;
        }

        public string SetUpload(Book book, byte[] data)
        {
            if (data == null || data.Length == 0)
            {
                return "Choose an image file";
            }

            if (data.Length > TalearrCoverUpload.MaximumBytes)
            {
                return "That file is larger than 20 MB";
            }

            var problem = Check(data, null, "That file is");
            if (problem != null)
            {
                return problem;
            }

            string token;
            try
            {
                token = _uploads.Save(book.Id, data);
            }
            catch (Exception ex)
            {
                _logger.Warn(ex, "Talearr: could not keep the uploaded cover of book {0}", book.Id);
                return "The cover could not be saved";
            }

            if (!_choices.Set(book.Id, token))
            {
                return "The cover could not be saved";
            }

            Apply(book);
            return null;
        }

        // Null when the bytes are a usable cover, else what is wrong with them.
        private static string Check(byte[] data, string url, string subject)
        {
            CoverImageInfo info;
            try
            {
                info = CoverImageFormats.Identify(data);
            }
            catch (Exception)
            {
                return $"{subject} not a JPEG, PNG, WebP, GIF or BMP image";
            }

            if (MediaCoverRendition.InspectDownloadedImage(url, data, out _))
            {
                return "That image is a \"no cover\" placeholder";
            }

            if (Math.Min(info.Width, info.Height) < MinimumShortSide)
            {
                return $"That image is too small ({info.Width} x {info.Height})";
            }

            return null;
        }

        public string Clear(Book book)
        {
            if (_choices.GetUrl(book.Id) == null)
            {
                return null;
            }

            if (!_choices.Clear(book.Id))
            {
                return "The cover could not be saved";
            }

            _uploads.Remove(book.Id);
            _covers.RemoveBookCovers(book.Id);
            Apply(book);
            return null;
        }

        private void Apply(Book book)
        {
            _covers.EnsureBookCovers(book);
            _eventAggregator.PublishEvent(new MediaCoversUpdatedEvent(book));
        }
    }
}
