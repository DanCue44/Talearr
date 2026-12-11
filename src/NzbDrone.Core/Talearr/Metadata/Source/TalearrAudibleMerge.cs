using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Text.RegularExpressions;
using NzbDrone.Core.Books;
using NzbDrone.Core.MetadataSource;
using NzbDrone.Core.MetadataSource.BookInfo.V5;
using NzbDrone.Core.Parser;

namespace NzbDrone.Core.Talearr.Metadata.Source
{
    public sealed class TalearrAudibleMergeStats
    {
        public int Matched { get; set; }
        public int EditionsAdded { get; set; }
        public int AsinsFilled { get; set; }
        public int SeriesFilled { get; set; }
        public int SeriesCreated { get; set; }
        public int BooksAdded { get; set; }
        public int SeriesJoined { get; set; }
        public bool Changed => EditionsAdded + AsinsFilled + SeriesFilled + SeriesCreated + SeriesJoined + BooksAdded > 0;

        public override string ToString()
        {
            return $"{Matched} matched, {EditionsAdded} audiobook editions, {AsinsFilled} ASINs, {SeriesFilled} series places, {SeriesCreated} new series, {SeriesJoined} joined series, {BooksAdded} new books";
        }
    }

    // Talearr: adds an author's Audible catalog to a payload from Talearr's source (Hardcover).
    //
    // Fill (every author): a Hardcover book with no audiobook edition gets Audible's editions; a
    // book in no series gets Audible's series and place; a numbered place Hardcover left empty is
    // filled; a lone audiobook edition without an ASIN gets Audible's when the narrator agrees.
    // Hardcover's own values are never replaced.
    //
    // Audible leads (authors set to Audible): every matched book also gets Audible's editions,
    // ranked first for edition selection; Audible's series and places win; audiobooks Hardcover
    // does not list for the author are added as books of their own (az:{ASIN}), collections as
    // omnibus books.
    //
    // Kept (books added from an Audible search result, TalearrAudibleSourceSettings.GetKeptBooks):
    // in fill mode too, a kept listing Hardcover does not have is added as its own book, so the
    // added book stays in the author's payload.
    //
    // Ids: an Audible edition is az:{ASIN} (ConvertV5EditionToDomain appends -audiobook), an
    // Audible-only book az:{ASIN} of its first listing, a series Hardcover does not have
    // az:{series ASIN} (Series.AmazonSeriesAsin). Hardcover ids are never changed, so local rows
    // keep matching. Books are matched by ASIN, then by title (TalearrTitleNormalizer).
    public static class TalearrAudibleMerge
    {
        public const string SourceName = "Audible";
        public const string EditionFormat = "Audible Audio";

        private static readonly Regex CollectionRegex = new Regex(
            @"\b(?:box(?:ed)?\s+set|omnibus|collection|compilation|books?\s+\d+(?:\.\d+)?\s*(?:-|–|to|through|&|and)\s*\d+)\b",
            RegexOptions.Compiled | RegexOptions.IgnoreCase);

        private static readonly Regex SeriesLabelRegex = new Regex(
            @"^(?:.*[,:]\s*)?(?:book|volume|vol\.?|part|episode|novel)\s*\d+(?:\.\d+)?$",
            RegexOptions.Compiled | RegexOptions.IgnoreCase);

        private static readonly Regex ListSplitRegex = new Regex(@"\s*,\s*(?:and\s+)?|\s+&\s+", RegexOptions.Compiled | RegexOptions.IgnoreCase);
        private static readonly Regex VolumeTitleRegex = new Regex(@"\b(?:volume|vol\.?)\s*\d+$", RegexOptions.Compiled | RegexOptions.IgnoreCase);

        private static readonly Regex TagRegex = new Regex(@"<[^>]+>", RegexOptions.Compiled);
        private static readonly Regex BracketRegex = new Regex(@"\s*[\(\[](?<label>[^\)\]]*)[\)\]]", RegexOptions.Compiled);

        public static TalearrAudibleMergeStats Apply(V5AuthorResponse response, IEnumerable<AudibleCatalogItem> items, bool audibleLeads, string marketplace, IReadOnlyCollection<string> keptAsins = null)
        {
            var stats = new TalearrAudibleMergeStats();
            if (response?.Books == null)
            {
                return stats;
            }

            response.Series ??= new List<V5Series>();
            var domain = TalearrAudibleMarketplacesDomain(marketplace);

            var works = GroupWorks(items);
            MarkBundles(works, response.Books);
            var claimed = new HashSet<V5Book>();
            var matches = new List<(Work Work, V5Book Book)>();
            var placeMatched = new HashSet<V5Book>();
            var unmatched = new List<Work>();

            var places = SeriesPlaces(response);

            // A place match takes the one book in that place of the series, when the listing names
            // that book or names no book (its title is shared by listings at other places, like
            // "Viridian Gate Online" for The Illusionist 2 and 3).
            var sharedTitles = works
                .Where(w => !w.IsCollection)
                .GroupBy(w => TalearrTitleNormalizer.NormalizeFull(w.FullTitle), StringComparer.Ordinal)
                .Where(g => g.Count() > 1)
                .Select(g => g.Key)
                .ToHashSet(StringComparer.Ordinal);

            // Exact matches (ASIN, then the full title) first, so a looser title match never takes
            // a book another listing names exactly.
            foreach (var work in works.Where(w => !w.IsCollection))
            {
                if (work.IsBundle)
                {
                    unmatched.Add(work);
                    continue;
                }

                var book = MatchExact(response.Books, work);

                // A title match outside any series loses to the book in the listing's series place
                // that the listing names: Hardcover keeps bare copies like "Viridian Gate Online:
                // Nomad Soul: A litRPG Adventure" next to "Nomad Soul", The Illusionist #1, and the
                // profile filters drop the bare copy with the audiobook on it.
                if (book != null && !places.ContainsKey(book) && !HasWorkAsin(book, work))
                {
                    var placed = MatchBySeriesPlace(response.Books.Where(b => !claimed.Contains(b)), work, places, sharedTitles);
                    if (placed != null)
                    {
                        book = placed;
                        placeMatched.Add(book);
                    }
                }

                if (book != null && claimed.Add(book))
                {
                    matches.Add((work, book));
                }
                else if (book == null)
                {
                    unmatched.Add(work);
                }
            }

            // Next a title Audible gives only after the series name, or not at all (see sharedTitles),
            // before a looser title match can hand the listing to a bare copy outside the series.
            foreach (var work in unmatched.Where(w => !w.IsBundle).ToList())
            {
                var book = MatchBySeriesPlace(response.Books.Where(b => !claimed.Contains(b)), work, places, sharedTitles);
                if (book != null && claimed.Add(book))
                {
                    matches.Add((work, book));
                    placeMatched.Add(book);
                    unmatched.Remove(work);
                }
            }

            foreach (var work in unmatched.Where(w => !w.IsBundle).ToList())
            {
                var book = MatchLoose(response.Books.Where(b => !claimed.Contains(b) && !OtherPlace(b, work, places)), work);
                if (book != null && claimed.Add(book))
                {
                    matches.Add((work, book));
                    unmatched.Remove(work);
                }
            }

            // Last, the same main title in the same place of the same series ("Formation: Age of
            // Expansion" and "Formation", both The Ghost Squadron #1). "Sunkiller: Odyssey" is
            // book 2 and stays apart from "Sunkiller".
            foreach (var work in unmatched.Where(w => !w.IsBundle).ToList())
            {
                var book = MatchByPlace(response.Books.Where(b => !claimed.Contains(b)), work, places);
                if (book != null && claimed.Add(book))
                {
                    matches.Add((work, book));
                    unmatched.Remove(work);
                }
            }

            var kept = new HashSet<string>(keptAsins ?? Array.Empty<string>(), StringComparer.OrdinalIgnoreCase);

            foreach (var (work, book) in matches)
            {
                stats.Matched++;
                FillBook(response, book, work, audibleLeads, domain, stats, placeMatched.Contains(book));
                KeepListing(book, work, kept, domain, placeMatched.Contains(book), stats);
            }

            if (audibleLeads || kept.Count > 0)
            {
                foreach (var work in unmatched.Concat(works.Where(w => w.IsCollection))
                             .Where(w => audibleLeads || w.Items.Any(i => kept.Contains(i.Asin))))
                {
                    if (response.Books.Any(b => b?.Editions?.Any(e => SharesAsin(e, work)) == true))
                    {
                        continue;
                    }

                    var book = NewBook(work, domain);
                    response.Books.Add(book);
                    stats.BooksAdded++;
                    PlaceInSeries(response, book, work, audibleLeads: true, stats);
                }
            }

            JoinRenamedSeries(response, audibleLeads, stats);

            if (stats.Changed && response.Summary != null)
            {
                response.Summary.TotalBooks = response.Books.Count;
                response.Summary.TotalSeries = response.Series.Count;
                if (response.Summary.FormatsAvailable != null)
                {
                    response.Summary.FormatsAvailable.Audiobook = response.Books.Count(b => b.HasAudiobook);
                }
            }

            return stats;
        }

        // One work: the Audible listings of the same title (a re-recording, an abridged version).
        internal sealed class Work
        {
            public List<AudibleCatalogItem> Items { get; } = new List<AudibleCatalogItem>();
            public AudibleCatalogItem Lead { get; set; }
            public string Title { get; set; }
            public string Subtitle { get; set; }
            public bool IsCollection { get; set; }

            // Holds several books (see MarkBundles): never matched to one of them.
            public bool IsBundle { get; set; }

            public string FullTitle => string.IsNullOrWhiteSpace(Subtitle) ? Title : $"{Title}: {Subtitle}";
        }

        internal static List<Work> GroupWorks(IEnumerable<AudibleCatalogItem> items)
        {
            var works = new List<Work>();
            var byKey = new Dictionary<string, Work>(StringComparer.Ordinal);

            foreach (var item in (items ?? Enumerable.Empty<AudibleCatalogItem>())
                         .Where(i => i != null && !string.IsNullOrWhiteSpace(i.Asin) && !string.IsNullOrWhiteSpace(i.Title))
                         .GroupBy(i => i.Asin, StringComparer.OrdinalIgnoreCase)
                         .Select(g => g.First()))
            {
                var subtitle = WorkSubtitle(item);
                var title = WorkTitle(item);
                var fullTitle = string.IsNullOrWhiteSpace(subtitle) ? title : $"{title}: {subtitle}";
                var collection = IsCollection(item);
                // Some series title every book after the series ("Viridian Gate Online", subtitle
                // "Illusionist Series, Book 2"), so listings at different places stay apart.
                var key = (collection ? "c|" : "w|") + TalearrTitleNormalizer.NormalizeFull(fullTitle) + PlaceKey(item);

                if (!byKey.TryGetValue(key, out var work))
                {
                    work = new Work { Title = title, Subtitle = subtitle, IsCollection = collection };
                    byKey[key] = work;
                    works.Add(work);
                }

                work.Items.Add(item);
            }

            foreach (var work in works)
            {
                // The original unabridged recording leads; abridged and later ones are editions.
                work.Items.Sort((a, b) =>
                {
                    var unabridged = IsUnabridged(b).CompareTo(IsUnabridged(a));
                    return unabridged != 0 ? unabridged : string.CompareOrdinal(a.ReleaseDate ?? "9999", b.ReleaseDate ?? "9999");
                });
                work.Lead = work.Items[0];
            }

            return works;
        }

        // Talearr #28: "The Dead Man Volume 1", subtitle "Face of Evil, Ring of Knives, Hell in
        // Heaven", holds three books and sits in the series place of the first. A listing whose
        // subtitle lists books is a book of its own, not the first book it names: when two or more
        // of the listed titles are books of the author, or one is and the title ends in a volume
        // number. It is not marked as an omnibus, so metadata profiles that skip those keep it.
        // "Face of Evil, Ring of Knives, Hell in Heaven": two or more titles.
        internal static bool IsBookList(string subtitle)
        {
            return ListSplitRegex.Split(subtitle ?? string.Empty)
                .Select(TalearrTitleNormalizer.NormalizeFull)
                .Where(t => t.Length > 0)
                .Distinct(StringComparer.Ordinal)
                .Count() >= 2;
        }

        private static void MarkBundles(List<Work> works, List<V5Book> books)
        {
            var titles = books
                .Where(b => b != null)
                .SelectMany(b => new[] { b.Title, BookTitle(b) })
                .Select(TalearrTitleNormalizer.NormalizeFull)
                .Where(t => t.Length > 0)
                .ToHashSet(StringComparer.Ordinal);

            foreach (var work in works.Where(w => !w.IsCollection && !string.IsNullOrWhiteSpace(w.Subtitle)))
            {
                var parts = ListSplitRegex.Split(work.Subtitle)
                    .Select(TalearrTitleNormalizer.NormalizeFull)
                    .Where(t => t.Length > 0)
                    .Distinct(StringComparer.Ordinal)
                    .ToList();

                if (parts.Count < 2 ||
                    titles.Contains(TalearrTitleNormalizer.NormalizeFull(work.Title)) ||
                    titles.Contains(TalearrTitleNormalizer.NormalizeFull(work.FullTitle)))
                {
                    continue;
                }

                var named = parts.Count(titles.Contains);
                if (named >= 2 || (named == 1 && VolumeTitleRegex.IsMatch(work.Title ?? string.Empty)))
                {
                    work.IsBundle = true;
                }
            }
        }

        internal static bool IsCollection(AudibleCatalogItem item)
        {
            return CollectionRegex.IsMatch(item.Title ?? string.Empty) ||
                   CollectionRegex.IsMatch(item.Subtitle ?? string.Empty) ||
                   item.Series.Any(s => (s.Sequence ?? string.Empty).IndexOfAny(new[] { '-', ',', '–' }) > 0);
        }

        // Audible puts "Symbiote Wars, Book 4" in the subtitle; that names the series place, not
        // the work.
        internal static string WorkSubtitle(AudibleCatalogItem item)
        {
            var subtitle = item.Subtitle?.Trim();
            if (string.IsNullOrEmpty(subtitle) || SeriesLabelRegex.IsMatch(subtitle))
            {
                return null;
            }

            var normalized = TalearrSourceGapFill.Normalize(subtitle);
            if (item.Series.Any(s => normalized.Contains(TalearrSourceGapFill.Normalize(s.Title), StringComparison.Ordinal)))
            {
                return null;
            }

            return subtitle;
        }

        private static V5Book MatchExact(List<V5Book> books, Work work)
        {
            var asins = new HashSet<string>(work.Items.Select(i => i.Asin), StringComparer.OrdinalIgnoreCase);
            var byAsin = books.Where(b => b?.Editions?.Any(e => EditionAsins(e).Any(asins.Contains)) == true).ToList();
            if (byAsin.Count == 1)
            {
                return byAsin[0];
            }

            var full = TalearrTitleNormalizer.NormalizeFull(work.FullTitle);
            var main = TalearrTitleNormalizer.NormalizeFull(work.Title);
            var byTitle = books
                .Where(b => b != null && (TalearrTitleNormalizer.NormalizeFull(BookTitle(b)) == full ||
                                          TalearrTitleNormalizer.NormalizeFull(b.Title) == main))
                .ToList();

            return Pick(byTitle, work);
        }

        // Audible sometimes puts the series place in brackets after the title: "Monuments to the
        // Dead (The Forgotten Ship Book 8)".
        internal static string WorkTitle(AudibleCatalogItem item)
        {
            var title = BracketRegex.Replace(item.Title ?? string.Empty, match =>
            {
                var label = match.Groups["label"].Value.Trim();
                var normalized = TalearrSourceGapFill.Normalize(label);
                return SeriesLabelRegex.IsMatch(label) ||
                       item.Series.Any(s => normalized.Contains(TalearrSourceGapFill.Normalize(s.Title), StringComparison.Ordinal))
                    ? " "
                    : match.Value;
            });

            title = Regex.Replace(title, @"\s{2,}", " ").Trim();
            return TalearrTitleNormalizer.CleanDisplayTitle(title.Length == 0 ? item.Title : title);
        }

        // Each book's places as "series|position" (normalized), from the series lists and the
        // book's own series.
        private static Dictionary<V5Book, HashSet<string>> SeriesPlaces(V5AuthorResponse response)
        {
            var byId = response.Books.Where(b => b?.Id != null).GroupBy(b => b.Id).ToDictionary(g => g.Key, g => g.First());
            var places = new Dictionary<V5Book, HashSet<string>>();

            void Add(V5Book book, string series, string position)
            {
                if (book == null || string.IsNullOrWhiteSpace(series) || !IsNumber(position))
                {
                    return;
                }

                if (!places.TryGetValue(book, out var set))
                {
                    set = new HashSet<string>(StringComparer.Ordinal);
                    places[book] = set;
                }

                set.Add($"{TalearrSourceGapFill.Normalize(series)}|{NormalizeNumber(position)}");
            }

            foreach (var series in response.Series.Where(s => s?.Books != null))
            {
                foreach (var member in series.Books.Where(m => m?.BookId != null))
                {
                    byId.TryGetValue(member.BookId, out var book);
                    Add(book, series.Name, member.Position);
                }
            }

            foreach (var book in byId.Values)
            {
                Add(book, book.SeriesName, book.SeriesPosition);
            }

            return places;
        }

        // The book holds another number in a series the listing names ("Sunkiller" #1 against
        // "Sunkiller: Odyssey", Sunkiller book 2).
        private static bool OtherPlace(V5Book book, Work work, Dictionary<V5Book, HashSet<string>> places)
        {
            if (!places.TryGetValue(book, out var bookPlaces))
            {
                return false;
            }

            foreach (var series in work.Lead.Series.Where(s => IsNumber(s.Sequence)))
            {
                var name = TalearrSourceGapFill.Normalize(series.Title) + "|";
                var held = bookPlaces.Where(p => p.StartsWith(name, StringComparison.Ordinal)).ToList();
                if (held.Count > 0 && !held.Contains(name + NormalizeNumber(series.Sequence)))
                {
                    return true;
                }
            }

            return false;
        }

        private static V5Book MatchByPlace(IEnumerable<V5Book> books, Work work, Dictionary<V5Book, HashSet<string>> places)
        {
            var main = TalearrTitleNormalizer.NormalizeMain(work.Title);
            var workPlaces = work.Lead.Series
                .Where(s => IsNumber(s.Sequence))
                .Select(s => $"{TalearrSourceGapFill.Normalize(s.Title)}|{NormalizeNumber(s.Sequence)}")
                .ToList();

            if (main.Length == 0 || workPlaces.Count == 0)
            {
                return null;
            }

            var candidates = books
                .Where(b => b != null &&
                            TalearrTitleNormalizer.NormalizeMain(b.Title) == main &&
                            places.TryGetValue(b, out var bookPlaces) && workPlaces.Any(bookPlaces.Contains))
                .ToList();

            return candidates.Count == 1 ? candidates[0] : null;
        }

        private static V5Book MatchBySeriesPlace(IEnumerable<V5Book> books, Work work, Dictionary<V5Book, HashSet<string>> places, HashSet<string> sharedTitles)
        {
            var workPlaces = work.Lead.Series
                .Where(s => IsNumber(s.Sequence))
                .Select(s => $"{TalearrSourceGapFill.Normalize(s.Title)}|{NormalizeNumber(s.Sequence)}")
                .ToList();

            if (workPlaces.Count == 0)
            {
                return null;
            }

            var candidates = books
                .Where(b => b != null && !b.IsOmnibus &&
                            places.TryGetValue(b, out var bookPlaces) && workPlaces.Any(bookPlaces.Contains))
                .ToList();

            if (candidates.Count != 1)
            {
                return null;
            }

            var book = candidates[0];
            var full = TalearrTitleNormalizer.NormalizeFull(work.FullTitle);
            var named = new[] { BookTitle(book), book.Title }
                .Select(TalearrTitleNormalizer.NormalizeFull)
                .Any(t => t.Length > 0 && $" {full} ".Contains($" {t} ", StringComparison.Ordinal));

            return named || sharedTitles.Contains(full) ? book : null;
        }

        private static bool HasWorkAsin(V5Book book, Work work)
        {
            return book.Editions?.Any(e => EditionAsins(e).Any(a => work.Items.Any(i => string.Equals(i.Asin, a, StringComparison.OrdinalIgnoreCase)))) == true;
        }

        private static bool SharesMainTitle(string editionTitle, string bookTitle)
        {
            var edition = TalearrTitleNormalizer.NormalizeFull(editionTitle);
            var book = TalearrTitleNormalizer.NormalizeFull(bookTitle);
            if (edition.Length == 0 || book.Length == 0)
            {
                return true;
            }

            return $" {edition} ".Contains($" {book} ", StringComparison.Ordinal) ||
                   $" {book} ".Contains($" {edition} ", StringComparison.Ordinal);
        }

        private static string PlaceKey(AudibleCatalogItem item)
        {
            var series = item.Series.FirstOrDefault(s => IsNumber(s.Sequence));
            return series == null ? string.Empty : $"|{TalearrSourceGapFill.Normalize(series.Title)}|{NormalizeNumber(series.Sequence)}";
        }

        private static V5Book MatchLoose(IEnumerable<V5Book> books, Work work)
        {
            var candidates = books
                .Where(b => b != null && !b.IsOmnibus && TalearrTitleNormalizer.IsSameWorkTitle(BookTitle(b), work.FullTitle))
                .ToList();

            return Pick(candidates, work);
        }

        // One candidate, or the one in the same series when there are several.
        private static V5Book Pick(List<V5Book> candidates, Work work)
        {
            if (candidates.Count <= 1)
            {
                return candidates.FirstOrDefault();
            }

            var seriesNames = work.Lead.Series.Select(s => TalearrSourceGapFill.Normalize(s.Title)).ToList();
            var inSeries = candidates
                .Where(b => seriesNames.Contains(TalearrSourceGapFill.Normalize(b.SeriesName)))
                .ToList();

            return inSeries.Count == 1 ? inSeries[0] : null;
        }

        private static void FillBook(V5AuthorResponse response, V5Book book, Work work, bool audibleLeads, string domain, TalearrAudibleMergeStats stats, bool byPlace = false)
        {
            book.Editions ??= new List<V5Edition>();
            var audio = book.Editions.Where(e => e?.ReadingFormatId == TalearrHardcoverMapper.V5Audio).ToList();

            if (audio.Count == 0 || audibleLeads)
            {
                var rank = audibleLeads ? book.Editions.Select(e => e?.RatingCount ?? 0).DefaultIfEmpty(0).Max() + work.Items.Count : 0;
                foreach (var item in work.Items)
                {
                    if (book.Editions.Any(e => EditionAsins(e).Contains(item.Asin, StringComparer.OrdinalIgnoreCase)))
                    {
                        continue;
                    }

                    var edition = NewEdition(item, work, domain);
                    if (byPlace || !SharesMainTitle(edition.Title, book.Title))
                    {
                        // Matched by series place: Audible's title leads with the series
                        // ("Viridian Gate Online: Sharper's Coin"), so the recording keeps the
                        // book's own title.
                        edition.Title = book.Title;
                        edition.Subtitle = TalearrTitleNormalizer.NormalizeFull(book.Subtitle) == TalearrTitleNormalizer.NormalizeFull(book.Title) ? null : book.Subtitle;
                    }

                    edition.RatingCount = rank > 0 ? rank-- : 0;
                    book.Editions.Add(edition);
                    stats.EditionsAdded++;
                }

                book.HasAudiobook = true;
                book.DurationSeconds ??= work.Lead.RuntimeMinutes * 60;
            }
            else if (audio.All(e => EditionAsins(e).Count == 0))
            {
                // Hardcover's audiobook listing often has no ASIN; the ASIN is what links an
                // Audiobookshelf item and the recordings facts to it.
                var unnamed = audio.Where(e => string.IsNullOrWhiteSpace(e.Asin)).ToList();
                if (unnamed.Count == 1 && SameNarrators(unnamed[0], work.Lead))
                {
                    unnamed[0].Asin = work.Lead.Asin;
                    unnamed[0].Asins = new List<string> { work.Lead.Asin };
                    stats.AsinsFilled++;
                }
            }

            PlaceInSeries(response, book, work, audibleLeads, stats);
        }

        // Talearr #13: a listing added from an Audible search result (kept) that is Hardcover's
        // book stays findable by its ASIN: when none of the book's editions has it (Hardcover's
        // audiobook edition carries another ASIN or none), its Audible edition is added to the
        // book. Without it the add of a Publisher's Pack waited forever for a book it had already
        // added.
        private static void KeepListing(V5Book book, Work work, HashSet<string> kept, string domain, bool byPlace, TalearrAudibleMergeStats stats)
        {
            if (kept.Count == 0)
            {
                return;
            }

            book.Editions ??= new List<V5Edition>();
            foreach (var item in work.Items.Where(i => kept.Contains(i.Asin)))
            {
                if (book.Editions.Any(e => EditionAsins(e).Contains(item.Asin, StringComparer.OrdinalIgnoreCase)))
                {
                    continue;
                }

                var edition = NewEdition(item, work, domain);
                if (byPlace || !SharesMainTitle(edition.Title, book.Title))
                {
                    edition.Title = book.Title;
                    edition.Subtitle = TalearrTitleNormalizer.NormalizeFull(book.Subtitle) == TalearrTitleNormalizer.NormalizeFull(book.Title) ? null : book.Subtitle;
                }

                edition.RatingCount = 0;
                book.Editions.Add(edition);
                book.HasAudiobook = true;
                stats.EditionsAdded++;
            }
        }

        private static void PlaceInSeries(V5AuthorResponse response, V5Book book, Work work, bool audibleLeads, TalearrAudibleMergeStats stats)
        {
            var audibleSeries = work.Lead.Series.FirstOrDefault(s => IsNumber(s.Sequence)) ?? work.Lead.Series.FirstOrDefault();
            if (audibleSeries == null)
            {
                return;
            }

            var position = IsNumber(audibleSeries.Sequence) ? NormalizeNumber(audibleSeries.Sequence) : audibleSeries.Sequence;
            var name = TalearrSourceGapFill.Normalize(audibleSeries.Title);
            var memberships = response.Series.Where(s => s?.Books?.Any(m => m?.BookId == book.Id) == true).ToList();
            var target = response.Series.FirstOrDefault(s => s != null &&
                (TalearrSourceGapFill.Normalize(s.Name) == name ||
                 (audibleSeries.Asin != null && string.Equals(StripPrefix(s.AmazonSeriesAsin), audibleSeries.Asin, StringComparison.OrdinalIgnoreCase))));

            // Fill: a book Hardcover already places in another series keeps that.
            if (!audibleLeads && target == null && (memberships.Count > 0 || !string.IsNullOrWhiteSpace(book.SeriesName)))
            {
                return;
            }

            if (target == null)
            {
                if (audibleSeries.Asin == null)
                {
                    return;
                }

                var id = $"az:{audibleSeries.Asin}";
                target = new V5Series
                {
                    Id = id,
                    AmazonSeriesAsin = id,
                    Name = audibleSeries.Title,
                    SeriesType = "main",
                    ProviderUrls = new ProviderUrlMap()
                };
                response.Series.Add(target);
                stats.SeriesCreated++;
            }

            target.Books ??= new List<V5SeriesBook>();
            var member = target.Books.FirstOrDefault(m => m?.BookId == book.Id);
            if (member == null)
            {
                target.Books.Add(new V5SeriesBook
                {
                    BookId = book.Id,
                    Title = book.Title,
                    Position = position,
                    CoverUrl = book.CoverUrl,
                    IsPrimary = IsWholeNumber(position)
                });
                stats.SeriesFilled++;
            }
            else if (position != null && (string.IsNullOrWhiteSpace(member.Position) || (audibleLeads && member.Position != position)))
            {
                member.Position = position;
                member.IsPrimary = IsWholeNumber(position);
                stats.SeriesFilled++;
            }

            target.TotalBooks = Math.Max(target.TotalBooks, target.Books.Count);
            target.PrimaryBooks = Math.Max(target.PrimaryBooks, target.Books.Count(m => m.IsPrimary == true));
            target.Numbered |= target.Books.Any(m => !string.IsNullOrWhiteSpace(m.Position));

            if (string.IsNullOrWhiteSpace(book.SeriesName) || audibleLeads ||
                (TalearrSourceGapFill.Normalize(book.SeriesName) == TalearrSourceGapFill.Normalize(target.Name) && string.IsNullOrWhiteSpace(book.SeriesPosition)))
            {
                book.SeriesName = target.Name;
                book.SeriesPosition = position;
            }
        }

        // Talearr #14: Audible and Hardcover can name one series differently ("Uplink Squadron
        // Series" against "Uplink Squadron"), which listed every book twice. A series only Audible
        // has (Audible id, no Hardcover or Goodreads id) joins a Hardcover-only series when all of
        // these hold: the names match once a trailing "Series" is dropped, each is the only series
        // of its source with that name, and they share at least one book. Anything else stays apart.
        private static void JoinRenamedSeries(V5AuthorResponse response, bool audibleLeads, TalearrAudibleMergeStats stats)
        {
            static bool Has(string id) => !string.IsNullOrWhiteSpace(id);

            var audibleOnly = response.Series
                .Where(s => s != null && Has(s.AmazonSeriesAsin) && !Has(s.HardcoverSeriesId) && !Has(s.GoodreadsSeriesId))
                .ToList();
            var hardcoverOnly = response.Series
                .Where(s => s != null && Has(s.HardcoverSeriesId) && !Has(s.AmazonSeriesAsin) && !Has(s.GoodreadsSeriesId))
                .ToList();

            foreach (var audible in audibleOnly)
            {
                var key = SeriesNameKey(audible.Name);
                if (key.Length == 0 || audibleOnly.Count(s => SeriesNameKey(s.Name) == key) != 1)
                {
                    continue;
                }

                var matches = hardcoverOnly.Where(s => SeriesNameKey(s.Name) == key).ToList();
                if (matches.Count != 1)
                {
                    continue;
                }

                var hardcover = matches[0];
                hardcover.Books ??= new List<V5SeriesBook>();
                var audibleBooks = (audible.Books ?? new List<V5SeriesBook>()).Where(m => m?.BookId != null).ToList();
                if (!audibleBooks.Any(m => hardcover.Books.Any(h => h?.BookId == m.BookId)))
                {
                    continue;
                }

                foreach (var member in audibleBooks)
                {
                    var existing = hardcover.Books.FirstOrDefault(h => h?.BookId == member.BookId);
                    if (existing == null)
                    {
                        hardcover.Books.Add(member);
                    }
                    else if (!string.IsNullOrWhiteSpace(member.Position) &&
                             (string.IsNullOrWhiteSpace(existing.Position) || (audibleLeads && existing.Position != member.Position)))
                    {
                        existing.Position = member.Position;
                        existing.IsPrimary = member.IsPrimary;
                    }
                }

                // The name without the trailing "Series" is the one kept.
                var oldNames = new[] { TalearrSourceGapFill.Normalize(audible.Name), TalearrSourceGapFill.Normalize(hardcover.Name) };
                if (EndsWithSeriesWord(hardcover.Name) && !EndsWithSeriesWord(audible.Name))
                {
                    hardcover.Name = audible.Name;
                }

                foreach (var book in response.Books.Where(b => b != null && oldNames.Contains(TalearrSourceGapFill.Normalize(b.SeriesName))))
                {
                    book.SeriesName = hardcover.Name;
                }

                hardcover.TotalBooks = Math.Max(Math.Max(hardcover.TotalBooks, audible.TotalBooks), hardcover.Books.Count);
                hardcover.PrimaryBooks = Math.Max(hardcover.PrimaryBooks, hardcover.Books.Count(m => m.IsPrimary == true));
                hardcover.Numbered |= audible.Numbered;

                response.Series.Remove(audible);
                stats.SeriesJoined++;
            }
        }

        // A series name compared without case, punctuation, a leading article or a trailing "Series".
        internal static string SeriesNameKey(string name)
        {
            var key = TalearrSourceGapFill.Normalize(name);
            return EndsWithSeriesWord(name) ? key.Substring(0, key.Length - " series".Length).TrimEnd() : key;
        }

        private static bool EndsWithSeriesWord(string name)
        {
            var key = TalearrSourceGapFill.Normalize(name);
            return key.Length > " series".Length && key.EndsWith(" series", StringComparison.Ordinal);
        }

        private static V5Book NewBook(Work work, string domain)
        {
            var lead = work.Lead;
            var id = $"az:{lead.Asin}";
            var date = TalearrHardcoverMapper.ParseDate(lead.ReleaseDate);
            var editions = work.Items.Select(i => NewEdition(i, work, domain)).ToList();
            var url = $"https://www.{domain}/pd/{lead.Asin}";

            var book = new V5Book
            {
                Id = id,
                BaseBookId = id,
                Title = work.Title,
                Subtitle = work.Subtitle,
                Description = Text(lead.Summary),
                PublicationDate = date,
                PublicationYear = date?.Year,
                LanguageCode = LanguageCode(lead.Language),
                Publisher = lead.Publisher,
                DurationSeconds = lead.RuntimeMinutes * 60,
                CoverUrl = lead.ImageUrl,
                HasAudiobook = true,
                IsOmnibus = work.IsCollection,

                // Audible's listener ratings stand in for Hardcover's, so the metadata profile's
                // popularity rule can keep the book.
                RatingCount = work.Items.Sum(i => i.RatingCount ?? 0),
                RatingAverage = (decimal)WorkRating(work),
                Editions = editions,
                Links = new Dictionary<string, string> { ["audible"] = url },
                ProviderUrls = new ProviderUrlMap()
            };

            book.ProviderUrls.SetNormalized("audible", url);
            return book;
        }

        private static double WorkRating(Work work)
        {
            var rated = work.Items.Where(i => i.RatingCount > 0 && i.RatingAverage > 0).ToList();
            var votes = rated.Sum(i => i.RatingCount.Value);
            return votes == 0 ? 0 : rated.Sum(i => i.RatingAverage.Value * i.RatingCount.Value) / votes;
        }

        private static V5Edition NewEdition(AudibleCatalogItem item, Work work, string domain)
        {
            var url = $"https://www.{domain}/pd/{item.Asin}";
            var edition = new V5Edition
            {
                Id = $"az:{item.Asin}",
                ReadingFormatId = TalearrHardcoverMapper.V5Audio,
                Format = TalearrHardcoverMapper.FormatName(TalearrHardcoverMapper.V5Audio),
                EditionFormat = EditionFormat,
                EditionInfo = string.Equals(item.FormatType, "abridged", StringComparison.OrdinalIgnoreCase) ? "Abridged" : null,
                Title = WorkTitle(item),
                Subtitle = WorkSubtitle(item),
                Language = LanguageCode(item.Language),
                LanguageCode = LanguageCode(item.Language),
                Asin = item.Asin,
                Asins = new List<string> { item.Asin },
                DurationSeconds = item.RuntimeMinutes * 60,
                Publisher = item.Publisher,
                PublicationDate = TalearrHardcoverMapper.ParseDate(item.ReleaseDate),
                CoverUrl = item.ImageUrl ?? work.Lead.ImageUrl,
                Description = Text(item.Summary),
                ProviderUrls = new ProviderUrlMap()
            };

            var order = 0;
            foreach (var narrator in item.Narrators)
            {
                edition.Narrators.Add(new V5NarratorCredit
                {
                    Name = narrator,
                    Order = order,
                    IsPrimary = order == 0,
                    Role = "Narrator"
                });
                edition.NarratorNames.Add(narrator);
                order++;
            }

            edition.ProviderUrls.SetNormalized("audible", url);
            return edition;
        }

        private static string BookTitle(V5Book book)
        {
            return string.IsNullOrWhiteSpace(book.Subtitle) || TalearrTitleNormalizer.HasSubtitle(book.Title)
                ? book.Title
                : $"{book.Title}: {book.Subtitle}";
        }

        private static List<string> EditionAsins(V5Edition edition)
        {
            var asins = new List<string>();
            if (edition == null)
            {
                return asins;
            }

            foreach (var asin in new[] { edition.Asin }.Concat(edition.Asins ?? new List<string>()))
            {
                if (!string.IsNullOrWhiteSpace(asin) && !asins.Contains(asin.Trim(), StringComparer.OrdinalIgnoreCase))
                {
                    asins.Add(asin.Trim().ToUpperInvariant());
                }
            }

            return asins;
        }

        private static bool SharesAsin(V5Edition edition, Work work)
        {
            var asins = EditionAsins(edition);
            return work.Items.Any(i => asins.Contains(i.Asin, StringComparer.OrdinalIgnoreCase));
        }

        private static bool SameNarrators(V5Edition edition, AudibleCatalogItem item)
        {
            var names = (edition.NarratorNames ?? new List<string>())
                .Concat((edition.Narrators ?? new List<V5NarratorCredit>()).Select(n => n?.Name))
                .Select(TalearrSourceGapFill.Normalize)
                .Where(n => n.Length > 0)
                .ToList();

            return names.Count > 0 && item.Narrators.Any(n => names.Contains(TalearrSourceGapFill.Normalize(n)));
        }

        private static bool IsUnabridged(AudibleCatalogItem item)
        {
            return !string.Equals(item.FormatType, "abridged", StringComparison.OrdinalIgnoreCase);
        }

        private static bool IsNumber(string value)
        {
            return decimal.TryParse(value?.Trim(), NumberStyles.Number, CultureInfo.InvariantCulture, out _);
        }

        private static string NormalizeNumber(string value)
        {
            return decimal.Parse(value.Trim(), NumberStyles.Number, CultureInfo.InvariantCulture).ToString("0.##", CultureInfo.InvariantCulture);
        }

        private static bool IsWholeNumber(string position)
        {
            return decimal.TryParse(position, NumberStyles.Number, CultureInfo.InvariantCulture, out var number) && decimal.Truncate(number) == number;
        }

        private static string StripPrefix(string providerId)
        {
            return string.IsNullOrWhiteSpace(providerId) ? null : ProviderIdHelper.StripPrefix(providerId);
        }

        private static string Text(string html)
        {
            if (string.IsNullOrWhiteSpace(html))
            {
                return null;
            }

            var text = WebUtility.HtmlDecode(TagRegex.Replace(html, " "));
            return Regex.Replace(text, @"\s{2,}", " ").Trim();
        }

        // Audible's language names to the two-letter codes the edition languages use.
        internal static string LanguageCode(string language)
        {
            return (language ?? string.Empty).Trim().ToLowerInvariant() switch
            {
                "english" => "en",
                "french" => "fr",
                "german" => "de",
                "italian" => "it",
                "spanish" => "es",
                "japanese" => "ja",
                "portuguese" => "pt",
                "dutch" => "nl",
                _ => null
            };
        }

        private static string TalearrAudibleMarketplacesDomain(string marketplace)
        {
            return Recordings.TalearrAudibleMarketplaces.Get(marketplace).Domain;
        }
    }
}
