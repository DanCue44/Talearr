using NzbDrone.Core.Books;
using NzbDrone.Core.Datastore;

namespace NzbDrone.Core.Talearr
{
    /// <summary>
    /// The sorts of the Books page that the poster view, sorted here, did not know: it fell back to
    /// the title while the table and the overview, sorted in the page, followed the choice. The order
    /// is the page's own (bookIndexActions.js), books that are equal by title.
    /// </summary>
    public static class TalearrBookIndexSort
    {
        public const string Status = "status";
        public const string QualityProfile = "qualityprofileid";
        public const string FileCount = "bookfilecount";
        public const string Path = "path";

        // Not in the menu: the table's Author column, still chosen when the page is switched to posters.
        public const string AuthorName = "authorname";

        public static readonly string[] SortKeys = { Status, QualityProfile, FileCount, Path, AuthorName };

        public static string OrderBySql(string sortKey, string authors, string books, string fileStatistics, string direction, DatabaseType databaseType)
        {
            var yes = databaseType == DatabaseType.PostgreSQL ? "true" : "1";

            string ByFormat(string ebook, string audiobook) =>
                $"CASE WHEN {books}.\"MediaType\" = {(int)BookMediaType.Ebook} THEN {ebook} ELSE {audiobook} END";

            // The author's folder of the format; without one yet, where it would go, as the page shows it.
            string Folder(string format) =>
                $"COALESCE(NULLIF({authors}.\"{format}Path\", ''), RTRIM(NULLIF({authors}.\"{format}RootFolderPath\", ''), '/') || '/' || {authors}.\"Name\", '')";

            var folder = $"LOWER({ByFormat(Folder("Ebook"), Folder("Audiobook"))})";

            var value = sortKey switch
            {
                Status => $"CASE WHEN {books}.\"AudiobookMonitored\" = {yes} OR {books}.\"EbookMonitored\" = {yes} THEN 1 ELSE 0 END",
                QualityProfile => ByFormat($"COALESCE({authors}.\"EbookQualityProfileId\", 0)", $"COALESCE({authors}.\"AudiobookQualityProfileId\", 0)"),
                FileCount => $"COALESCE({fileStatistics}.\"BookFileCount\", 0)",
                AuthorName => $"LOWER(COALESCE(NULLIF({authors}.\"SortName\", ''), {authors}.\"Name\", ''))",
                _ => folder
            };

            // Books with no folder come last in both directions
            var emptyLast = sortKey == Path ? $"CASE WHEN {folder} = '' THEN 1 ELSE 0 END ASC, " : string.Empty;

            return $"{emptyLast}{value} {direction}, LOWER(COALESCE({books}.\"CleanTitle\", {books}.\"Title\", '')) ASC, {books}.\"Id\" ASC";
        }
    }
}
