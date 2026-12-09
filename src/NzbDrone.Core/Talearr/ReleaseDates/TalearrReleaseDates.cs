using System;
using System.Collections.Generic;
using System.Linq;
using NzbDrone.Core.Books;

namespace NzbDrone.Core.Talearr.ReleaseDates
{
    // Talearr: when a book is out. An audiobook book often keeps the work's
    // (print or ebook) release date while its audiobook edition comes out much
    // later, so for an audiobook book the date that counts is its monitored
    // audiobook edition's (the earliest, when several are monitored). The
    // book's stored date is left alone: naming, sorting and the author's latest
    // book keep using it. Ebook books keep the book's date.
    public static class TalearrReleaseDates
    {
        public static DateTime? AvailableDate(Book book, IEnumerable<Edition> editions)
        {
            if (book == null)
            {
                return null;
            }

            if (book.MediaType == BookMediaType.Audiobook)
            {
                var dated = (editions ?? Enumerable.Empty<Edition>())
                    .Where(edition => edition != null && edition.Monitored && !edition.IsEbook && edition.ReleaseDate.HasValue)
                    .Select(edition => edition.ReleaseDate.Value)
                    .ToList();

                if (dated.Count > 0)
                {
                    return dated.Min();
                }
            }

            return book.ReleaseDate;
        }

        // Uses the editions already on the book; only an audiobook book reads them.
        public static DateTime? AvailableDate(Book book)
        {
            if (book?.MediaType != BookMediaType.Audiobook)
            {
                return book?.ReleaseDate;
            }

            return AvailableDate(book, SafeEditions(book));
        }

        public static bool IsReleased(Book book, DateTime now)
        {
            var date = AvailableDate(book);
            return date.HasValue && date.Value <= now;
        }

        // The date the calendar and the book's API resource show: the first
        // monitored edition's, else the book's.
        public static DateTime? ShownDate(Book book, IEnumerable<Edition> editions)
        {
            var edition = (editions ?? Enumerable.Empty<Edition>())
                .Where(e => e != null && e.Monitored)
                .OrderBy(e => e.Id)
                .FirstOrDefault();

            return edition?.ReleaseDate ?? book?.ReleaseDate;
        }

        // SQL form of IsReleased for a books table or alias (quoted as needed,
        // for example "\"Books\"" or "b"). Needs ReleasedSqlParameters.
        public static string ReleasedSql(string books)
        {
            var monitoredAudiobookEditions = $@"SELECT 1 FROM ""Editions"" talearr_re WHERE talearr_re.""BookId"" = {books}.""Id"" AND talearr_re.""Monitored"" = @talearrTrue AND talearr_re.""IsEbook"" = @talearrFalse AND talearr_re.""ReleaseDate"" IS NOT NULL";

            return $@"(CASE WHEN {books}.""MediaType"" = @talearrAudiobookType AND EXISTS ({monitoredAudiobookEditions}) THEN EXISTS ({monitoredAudiobookEditions} AND talearr_re.""ReleaseDate"" <= @talearrReleasedBy) ELSE {books}.""ReleaseDate"" <= @talearrReleasedBy END)";
        }

        public static Dictionary<string, object> ReleasedSqlParameters(DateTime releasedBy)
        {
            return new Dictionary<string, object>
            {
                ["talearrAudiobookType"] = (int)BookMediaType.Audiobook,
                ["talearrTrue"] = true,
                ["talearrFalse"] = false,
                ["talearrReleasedBy"] = releasedBy
            };
        }

        private static List<Edition> SafeEditions(Book book)
        {
            try
            {
                return book?.Editions ?? new List<Edition>();
            }
            catch (Exception)
            {
                return new List<Edition>();
            }
        }
    }
}
