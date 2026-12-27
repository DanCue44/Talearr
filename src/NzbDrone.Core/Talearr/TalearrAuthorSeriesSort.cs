using NzbDrone.Core.Datastore;

namespace NzbDrone.Core.Talearr
{
    /// <summary>
    /// The "Author, Series" order of the Books page (#37): by author, then the author's series by
    /// name with their books in reading order, then the books that are in no series, by title.
    /// </summary>
    public static class TalearrAuthorSeriesSort
    {
        public const string SortKey = "authorseries";

        // After every numbered book of the series.
        private const string NoPosition = "999999";

        // The name the page sorts authors by in its other views, last name first ("scalzi, john").
        public static string AuthorSql(string authors)
        {
            return $"LOWER(COALESCE(NULLIF({authors}.\"SortNameLastFirst\", ''), {authors}.\"Name\", ''))";
        }

        public static string OrderBySql(string authors, string books, string direction, DatabaseType databaseType)
        {
            var title = $"LOWER(COALESCE({books}.\"CleanTitle\", {books}.\"Title\", ''))";
            var series = $"LOWER(COALESCE({books}.\"SeriesName\", ''))";

            return $"{AuthorSql(authors)} {direction}, " +
                   $"CASE WHEN {series} = '' THEN 1 ELSE 0 END ASC, " +
                   $"{series} {direction}, " +
                   $"{PositionSql(books, databaseType)} {direction}, " +
                   $"{title} {direction}, " +
                   $"{books}.\"Id\" {direction}";
        }

        // Positions are text such as "4.5" or "1-3". The leading number counts; PostgreSQL refuses to
        // cast anything else, SQLite reads the number by itself.
        private static string PositionSql(string books, DatabaseType databaseType)
        {
            var position = $"NULLIF({books}.\"SeriesPosition\", '')";

            return databaseType == DatabaseType.PostgreSQL
                ? $"CASE WHEN {position} IS NULL THEN {NoPosition} ELSE COALESCE(CAST(SUBSTRING({position} FROM '^[0-9]+[.]?[0-9]*') AS DOUBLE PRECISION), 0) END"
                : $"CAST(COALESCE({position}, '{NoPosition}') AS REAL)";
        }
    }
}
