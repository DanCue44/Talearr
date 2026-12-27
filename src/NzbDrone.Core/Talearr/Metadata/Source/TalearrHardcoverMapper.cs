using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using NzbDrone.Core.Books;
using NzbDrone.Core.MetadataSource;
using NzbDrone.Core.MetadataSource.BookInfo.V5;
using NzbDrone.Core.Parser;
using NzbDrone.Core.Talearr.Naming;

namespace NzbDrone.Core.Talearr.Metadata.Source
{
    // Talearr: turns a Hardcover author catalog into the metadata server's V5 author payload, so
    // the existing pipeline (BookInfoProxy.ConvertV5AuthorToDomain, the dual audiobook/ebook
    // rows, RefreshAuthorService.NormalizeRemoteBooks, metadata profiles, edition retention)
    // consumes it unchanged, the same way TalearrOpenLibraryMapper does for Open Library.
    //
    // Id shapes are the ones the metadata server already uses for Hardcover data, so a book the
    // server added keeps matching (BookIdentity work tokens, BookEditionIdentity edition ids):
    //   author   hc:{authors.id}                  (Author.HardcoverAuthorId)
    //   work     hc:{books.id}                    (V5Book.Id, BaseBookId, HardcoverBookId)
    //   edition  hc:edition:{editions.id}         (V5Edition.Id; HardcoverEditionId is the bare
    //                                              number). ConvertV5EditionToDomain appends
    //                                              -audiobook / -ebook for ForeignEditionId.
    //   series   hc:{series.id}                   (V5Series.Id and HardcoverSeriesId);
    //            members name works by hc:{books.id}
    // Hardcover duplicates (book_status_id 4 or canonical_id set) are not books of their own;
    // their ids are listed in the canonical work's provider_ids_all so a local row created from
    // the duplicate id still matches. Separate Hardcover books for one work ("Bound" and
    // "Bound (Unabridged)", "Moderation" and "Moderation: A Novel", or a title with a series
    // subtitle in the same place of the same series) are folded the same way (FoldTitleVariants),
    // as are audiobook listings titled with the book's series place or like one of its Hardcover
    // duplicates (FoldListingCopies).
    public static class TalearrHardcoverMapper
    {
        public const string SourceName = "Hardcover";
        public const string SiteUrl = "https://hardcover.app";

        // A Hardcover series whose whole name is a place ("Book 1", "Volume 2") is a data entry
        // mistake, not a series.
        private static readonly System.Text.RegularExpressions.Regex PlaceOnlySeriesName = new System.Text.RegularExpressions.Regex(
            @"^\s*(?:book|volume|vol\.?|part|episode|novel)\s*#?\s*\d+(?:\.\d+)?\s*$",
            System.Text.RegularExpressions.RegexOptions.Compiled | System.Text.RegularExpressions.RegexOptions.IgnoreCase);

        // V5 reading formats (V5Edition): 1 physical, 2 audio, 3 ebook.
        public const int V5Physical = 1;
        public const int V5Audio = 2;
        public const int V5Ebook = 3;

        public static string AuthorId(int id) => $"hc:{id}";
        public static string WorkId(int id) => $"hc:{id}";
        public static string EditionId(int id) => $"hc:edition:{id}";
        public static string SeriesId(int id) => $"hc:{id}";

        // Hardcover reading_format_id: 1 Physical, 2 Audio, 3 Both, 4 Ebook. "Both" is not
        // explained in the docs; it is treated as physical here (verify with a real token).
        // A missing id falls back to edition_format text.
        public static int ToV5ReadingFormat(int hardcoverFormatId, string editionFormat)
        {
            switch (hardcoverFormatId)
            {
                case 1:
                case 3:
                    return V5Physical;
                case 2:
                    return V5Audio;
                case 4:
                    return V5Ebook;
            }

            var format = editionFormat?.ToLowerInvariant() ?? string.Empty;
            if (format.Contains("audio"))
            {
                return V5Audio;
            }

            if (format.Contains("kindle") || format.Contains("ebook") || format.Contains("e-book") || format.Contains("epub") || format.Contains("digital"))
            {
                return V5Ebook;
            }

            return V5Physical;
        }

        public static string FormatName(int v5ReadingFormat)
        {
            return v5ReadingFormat switch
            {
                V5Audio => "audiobook",
                V5Ebook => "ebook",
                _ => "physical"
            };
        }

        // 1 -> "1", 1.5 -> "1.5", 2.0 -> "2".
        public static string FormatPosition(decimal? position, string details)
        {
            if (position.HasValue)
            {
                return position.Value.ToString("0.##", CultureInfo.InvariantCulture);
            }

            return string.IsNullOrWhiteSpace(details) ? null : details.Trim();
        }

        // joinSameNameSeries: the Settings > Metadata switch (#29), on by default.
        public static V5AuthorResponse BuildAuthorResponse(HardcoverAuthorCatalog catalog, bool joinSameNameSeries = true)
        {
            if (catalog?.Author == null)
            {
                return null;
            }

            var authorData = BuildAuthor(catalog.Author);

            var aliasesByCanonical = (catalog.DuplicateBooks ?? new List<HardcoverBookRecord>())
                .Where(d => d.CanonicalId.HasValue && d.CanonicalId.Value != d.Id)
                .GroupBy(d => d.CanonicalId.Value)
                .ToDictionary(g => g.Key, g => g.Select(d => d.Id).Distinct().ToList());

            var books = new List<V5Book>();
            var seen = new HashSet<int>();
            foreach (var record in FoldTitleVariants(catalog.Books, aliasesByCanonical, catalog.Series, catalog.DuplicateBooks))
            {
                if (record == null || !seen.Add(record.Id))
                {
                    continue;
                }

                // Books.Title is NOT NULL: one untitled Hardcover book failed a whole author's
                // refresh. Borrow an edition's title, or leave the book out.
                if (string.IsNullOrWhiteSpace(record.Title))
                {
                    record.Title = (record.Editions ?? new List<HardcoverEditionRecord>())
                        .Select(e => e?.Title)
                        .FirstOrDefault(t => !string.IsNullOrWhiteSpace(t));
                    if (record.Title == null)
                    {
                        continue;
                    }
                }

                record.Title = TalearrTitleNormalizer.CleanDisplayTitle(record.Title);
                aliasesByCanonical.TryGetValue(record.Id, out var aliases);
                var book = BuildBook(record, catalog.Series, aliases);
                if (book != null)
                {
                    books.Add(book);
                }
            }

            var series = BuildSeries(catalog);
            if (joinSameNameSeries)
            {
                JoinSameNameSeries(series);
            }

            var lastUpdated = new[] { catalog.Author.UpdatedAt }
                .Concat((catalog.Books ?? new List<HardcoverBookRecord>()).Select(b => b.UpdatedAt))
                .Where(d => d.HasValue)
                .Select(d => d.Value)
                .DefaultIfEmpty(DateTime.MinValue)
                .Max();

            return new V5AuthorResponse
            {
                TalearrSource = true,

                // Not the server's ETag; a stamp of the newest Hardcover updated_at, for logs.
                ETag = lastUpdated > DateTime.MinValue ? $"hc-{lastUpdated.ToUniversalTime().Ticks}" : null,
                Author = authorData,
                Books = books,
                Series = series,
                Summary = new V5Summary
                {
                    TotalBooks = books.Count,
                    TotalSeries = series.Count,
                    FormatsAvailable = new V5FormatsAvailable
                    {
                        Audiobook = books.Count(b => b.HasAudiobook),
                        Ebook = books.Count(b => b.HasEbook),
                        Physical = books.Count(b => b.HasPhysical)
                    }
                }
            };
        }

        // Talearr: Hardcover often has one book per audiobook listing or retitled printing of a
        // work ("Bound (Unabridged)", "The Housemaid (Unabridged Audiobook)", "Summer in the City:
        // A Novel"). Books whose titles are the same work title (TalearrTitleNormalizer.NormalizeFull)
        // become one book: the most read one is kept, the others' editions and series links are
        // added to it, and their ids become aliases so local rows made from them still match.
        // Compilations are never folded, but for FoldCompilationCopies.
        internal static List<HardcoverBookRecord> FoldTitleVariants(IEnumerable<HardcoverBookRecord> records,
                                                                    Dictionary<int, List<int>> aliasesByCanonical,
                                                                    IReadOnlyDictionary<int, HardcoverSeriesRecord> series = null,
                                                                    IEnumerable<HardcoverBookRecord> duplicates = null)
        {
            var result = new List<HardcoverBookRecord>();
            var groups = new Dictionary<string, List<HardcoverBookRecord>>(StringComparer.Ordinal);
            var order = new List<string>();

            foreach (var record in records ?? Enumerable.Empty<HardcoverBookRecord>())
            {
                if (record == null)
                {
                    continue;
                }

                var key = record.Compilation || string.IsNullOrWhiteSpace(record.Title)
                    ? null
                    : TalearrTitleNormalizer.NormalizeFull(record.Title);

                if (string.IsNullOrEmpty(key))
                {
                    key = $"#{record.Id}";
                }

                if (!groups.TryGetValue(key, out var group))
                {
                    group = new List<HardcoverBookRecord>();
                    groups[key] = group;
                    order.Add(key);
                }

                if (group.All(r => r.Id != record.Id))
                {
                    group.Add(record);
                }
            }

            FoldCompilationCopies(groups, order);
            FoldSeriesSubtitles(groups, order);
            FoldListingCopies(groups, order, series, duplicates);

            foreach (var key in order)
            {
                var group = groups[key];
                if (group.Count == 1)
                {
                    result.Add(group[0]);
                    continue;
                }

                var ranked = group
                    .OrderByDescending(r => r.UsersCount)
                    .ThenBy(r => TalearrTitleNormalizer.CleanDisplayTitle(r.Title).Length)
                    .ThenBy(r => r.Id)
                    .ToList();

                var primary = ranked[0].CopyForFold();
                primary.Title = ranked
                    .Select(r => TalearrTitleNormalizer.CleanDisplayTitle(r.Title))
                    .OrderBy(t => t.Length)
                    .First();

                var aliases = aliasesByCanonical.TryGetValue(primary.Id, out var existing) ? existing : new List<int>();
                foreach (var other in ranked.Skip(1))
                {
                    if (!aliases.Contains(other.Id))
                    {
                        aliases.Add(other.Id);
                    }

                    if (aliasesByCanonical.TryGetValue(other.Id, out var otherAliases))
                    {
                        aliases.AddRange(otherAliases.Where(a => !aliases.Contains(a)));
                    }

                    var editionIds = new HashSet<int>(primary.Editions.Where(e => e != null).Select(e => e.Id));
                    primary.Editions.AddRange((other.Editions ?? new List<HardcoverEditionRecord>()).Where(e => e != null && editionIds.Add(e.Id)));

                    var seriesIds = new HashSet<int>(primary.Series.Select(s => s.SeriesId));
                    primary.Series.AddRange((other.Series ?? new List<HardcoverBookSeriesRecord>()).Where(s => s != null && seriesIds.Add(s.SeriesId)));

                    primary.UsersCount += other.UsersCount;
                    primary.Description ??= other.Description;
                    primary.ImageUrl ??= other.ImageUrl;
                    primary.ReleaseDate ??= other.ReleaseDate;
                    primary.ReleaseYear ??= other.ReleaseYear;
                    primary.Pages ??= other.Pages;
                    primary.AudioSeconds ??= other.AudioSeconds;
                    primary.DefaultAudioEditionId ??= other.DefaultAudioEditionId;
                    primary.DefaultEbookEditionId ??= other.DefaultEbookEditionId;
                    if (other.UpdatedAt > primary.UpdatedAt)
                    {
                        primary.UpdatedAt = other.UpdatedAt;
                    }
                }

                aliasesByCanonical[primary.Id] = aliases;
                result.Add(primary);
            }

            return result;
        }

        // Talearr #40: Hardcover marks a novel made of novellas as a compilation ("The End of All
        // Things", Old Man's War 6) and can have a stray audiobook copy of it that is not marked, at
        // the same place of the series. Same title and same single place: one book, and not a box
        // set, as the copy says.
        private static void FoldCompilationCopies(Dictionary<string, List<HardcoverBookRecord>> groups, List<string> order)
        {
            foreach (var key in order.Where(k => k.StartsWith("#", StringComparison.Ordinal)).ToList())
            {
                var record = groups[key][0];
                if (!record.Compilation || string.IsNullOrWhiteSpace(record.Title) ||
                    !groups.TryGetValue(TalearrTitleNormalizer.NormalizeFull(record.Title), out var target))
                {
                    continue;
                }

                var places = target
                    .SelectMany(r => r.Series ?? new List<HardcoverBookSeriesRecord>())
                    .Where(s => s != null && !s.Compilation && s.Position.HasValue)
                    .Select(s => (s.SeriesId, s.Position.Value))
                    .ToHashSet();

                bool Shared(HardcoverBookSeriesRecord link)
                {
                    return link != null && link.Position.HasValue && IsSinglePlace(link.Details) &&
                           places.Contains((link.SeriesId, link.Position.Value));
                }

                if (!(record.Series ?? new List<HardcoverBookSeriesRecord>()).Any(Shared))
                {
                    continue;
                }

                var book = record.CopyForFold();
                book.Compilation = false;
                book.Series = book.Series
                    .Select(s => !Shared(s)
                        ? s
                        : new HardcoverBookSeriesRecord { SeriesId = s.SeriesId, Position = s.Position, Details = s.Details, Featured = s.Featured })
                    .ToList();

                target.Add(book);
                groups.Remove(key);
                order.Remove(key);
            }
        }

        // "6" or nothing, not "1-3".
        private static bool IsSinglePlace(string details)
        {
            return string.IsNullOrWhiteSpace(details) ||
                   decimal.TryParse(details.Trim(), NumberStyles.Number, CultureInfo.InvariantCulture, out _);
        }

        // Talearr: a subtitle that names the series is not a generic one, so "Rise of the Crimson
        // Order: A Crematoria Online LitRPG Novel" keeps its own key above. When such a book holds
        // the same numbered place in the same series as a book with the bare main title, the two
        // are one work listed twice: the subtitled group joins the bare one.
        private static void FoldSeriesSubtitles(Dictionary<string, List<HardcoverBookRecord>> groups, List<string> order)
        {
            foreach (var key in order.ToList())
            {
                if (key.StartsWith("#", StringComparison.Ordinal) || !groups.TryGetValue(key, out var group))
                {
                    continue;
                }

                var mainKeys = group
                    .Select(r => TalearrTitleNormalizer.NormalizeMain(r.Title))
                    .Where(m => !string.IsNullOrEmpty(m) && m != key)
                    .Distinct()
                    .ToList();

                foreach (var mainKey in mainKeys)
                {
                    if (!groups.TryGetValue(mainKey, out var target) || ReferenceEquals(target, group) || !SameSeriesPlace(group, target))
                    {
                        continue;
                    }

                    target.AddRange(group.Where(r => target.All(t => t.Id != r.Id)));
                    groups.Remove(key);
                    order.Remove(key);
                    break;
                }
            }
        }

        // Talearr #17: Hardcover also gains a book per audiobook listing whose title carries the
        // series place and that has no series link of its own ("On The Shoulders of Titans: Arcane
        // Ascension, Book 2" next to "On the Shoulders of Titans", Arcane Ascension 2), or that is
        // titled like one of the book's own Hardcover duplicates ("The Land: Monsters: A LitRPG
        // Saga", a duplicate of "The Land: Monsters"). Such a group joins the book when
        //   - its title without the series place is the book's title, or the book's title with a
        //     subtitle after it, and the book is in that series at that place, or
        //   - its title is the title of a Hardcover duplicate of the book and starts with the
        //     book's title,
        // exactly one book qualifies, and the group has no series place of its own that differs.
        private static void FoldListingCopies(Dictionary<string, List<HardcoverBookRecord>> groups,
                                              List<string> order,
                                              IReadOnlyDictionary<int, HardcoverSeriesRecord> series,
                                              IEnumerable<HardcoverBookRecord> duplicates)
        {
            var duplicateTitles = (duplicates ?? Enumerable.Empty<HardcoverBookRecord>())
                .Where(d => d != null && d.CanonicalId.HasValue && !string.IsNullOrWhiteSpace(d.Title))
                .GroupBy(d => TalearrTitleNormalizer.NormalizeFull(d.Title), StringComparer.Ordinal)
                .Where(g => g.Key.Length > 0)
                .ToDictionary(g => g.Key, g => g.Select(d => d.CanonicalId.Value).ToHashSet(), StringComparer.Ordinal);

            static bool Extends(string key, string target)
            {
                return key.Length > 0 && target.Length > 0 &&
                       (string.Equals(key, target, StringComparison.Ordinal) || key.StartsWith(target + " ", StringComparison.Ordinal));
            }

            bool HasPlace(List<HardcoverBookRecord> group, string seriesName, decimal position)
            {
                return group
                    .SelectMany(r => r.Series ?? new List<HardcoverBookSeriesRecord>())
                    .Any(s => s != null && !s.Compilation && s.Position == position &&
                              series != null && series.TryGetValue(s.SeriesId, out var record) &&
                              TalearrSeriesTitleCleaner.MatchesSeries(seriesName, record?.Name));
            }

            foreach (var key in order.ToList())
            {
                if (key.StartsWith("#", StringComparison.Ordinal) || !groups.TryGetValue(key, out var group))
                {
                    continue;
                }

                var targets = new HashSet<string>(StringComparer.Ordinal);
                foreach (var record in group)
                {
                    if (!TalearrSeriesTitleCleaner.TrySplitSeriesPlace(record.Title, out var baseTitle, out var seriesName, out var number) ||
                        !decimal.TryParse(number, NumberStyles.Number, CultureInfo.InvariantCulture, out var position))
                    {
                        continue;
                    }

                    var baseKey = TalearrTitleNormalizer.NormalizeFull(baseTitle);
                    targets.UnionWith(order.Where(other => other != key &&
                                                           !other.StartsWith("#", StringComparison.Ordinal) &&
                                                           groups.TryGetValue(other, out var candidate) &&
                                                           Extends(baseKey, other) &&
                                                           HasPlace(candidate, seriesName, position)));
                }

                if (targets.Count == 0 && duplicateTitles.TryGetValue(key, out var canonicalIds))
                {
                    targets.UnionWith(order.Where(other => other != key &&
                                                           !other.StartsWith("#", StringComparison.Ordinal) &&
                                                           groups.TryGetValue(other, out var candidate) &&
                                                           Extends(key, other) &&
                                                           candidate.Any(r => canonicalIds.Contains(r.Id))));
                }

                if (targets.Count != 1)
                {
                    continue;
                }

                var target = groups[targets.First()];
                var ownPlaces = group.SelectMany(r => r.Series ?? new List<HardcoverBookSeriesRecord>()).Any(s => s != null && !s.Compilation && s.Position.HasValue);
                if (ownPlaces && !SameSeriesPlace(group, target))
                {
                    continue;
                }

                target.AddRange(group.Where(r => target.All(t => t.Id != r.Id)));
                groups.Remove(key);
                order.Remove(key);
            }
        }

        private static bool SameSeriesPlace(List<HardcoverBookRecord> left, List<HardcoverBookRecord> right)
        {
            static IEnumerable<(int, decimal)> Places(List<HardcoverBookRecord> records)
            {
                return records
                    .SelectMany(r => r.Series ?? new List<HardcoverBookSeriesRecord>())
                    .Where(s => s != null && !s.Compilation && s.Position.HasValue)
                    .Select(s => (s.SeriesId, s.Position.Value));
            }

            return Places(left).Intersect(Places(right)).Any();
        }

        internal static V5AuthorData BuildAuthor(HardcoverAuthorRecord record)
        {
            var id = AuthorId(record.Id);
            var authorData = new V5AuthorData
            {
                Id = id,
                HardcoverAuthorId = id,
                Name = record.Name,
                SortName = record.Name,
                Slug = record.Slug,
                Bio = string.IsNullOrWhiteSpace(record.Bio) ? null : record.Bio.Trim(),
                BirthDate = record.BornDate,
                DeathDate = record.DeathDate,
                Pseudonyms = record.AlternateNames?.ToList() ?? new List<string>(),
                LastUpdated = record.UpdatedAt?.ToUniversalTime().ToString("o", CultureInfo.InvariantCulture),
                Isni = FirstIdentifier(record, "isni"),
                Viaf = FirstIdentifier(record, "viaf"),
                ProviderUrls = new ProviderUrlMap()
            };

            var hardcoverIds = new List<string> { id };
            if (record.CanonicalId.HasValue && record.CanonicalId.Value > 0 && record.CanonicalId.Value != record.Id)
            {
                hardcoverIds.Add(AuthorId(record.CanonicalId.Value));
            }

            authorData.ProviderIdsAllSnake["hc"] = hardcoverIds;

            // identifiers (jsonb) may name the same author elsewhere. Assumed keys: goodreads,
            // openlibrary / open_library, amazon. Values that do not look like ids are ignored.
            var goodreads = FirstIdentifier(record, "goodreads");
            if (goodreads != null && goodreads.All(char.IsDigit))
            {
                authorData.GoodreadsAuthorId = ProviderIdHelper.WithPrefix("gr", goodreads);
            }

            var openLibrary = FirstIdentifier(record, "openlibrary") ?? FirstIdentifier(record, "open_library");
            if (openLibrary != null)
            {
                var key = openLibrary.Trim().TrimEnd('/');
                key = key.Substring(key.LastIndexOf('/') + 1);
                if (key.StartsWith("OL", StringComparison.OrdinalIgnoreCase) && key.EndsWith("A", StringComparison.OrdinalIgnoreCase))
                {
                    authorData.OpenLibraryAuthorId = ProviderIdHelper.WithPrefix("ol", key.ToUpperInvariant());
                }
            }

            var amazon = FirstIdentifier(record, "amazon");
            if (amazon != null && ProviderIdHelper.TryNormalize($"az:{amazon}", "az", out var amazonId))
            {
                authorData.AudnexusAuthorId = amazonId;
            }

            if (!string.IsNullOrWhiteSpace(record.Slug))
            {
                authorData.ProviderUrls.SetNormalized("hardcover", $"{SiteUrl}/authors/{record.Slug}");
            }

            if (!string.IsNullOrWhiteSpace(record.ImageUrl))
            {
                authorData.Photos.Add(new V5AuthorPhoto { Url = record.ImageUrl, Provider = "hardcover", ProviderId = id, IsPrimary = true });
            }

            return authorData;
        }

        internal static V5Book BuildBook(HardcoverBookRecord record, IReadOnlyDictionary<int, HardcoverSeriesRecord> series, IEnumerable<int> aliasIds = null)
        {
            var workId = WorkId(record.Id);
            var bookUrl = string.IsNullOrWhiteSpace(record.Slug) ? null : $"{SiteUrl}/books/{record.Slug}";

            var editions = (record.Editions ?? new List<HardcoverEditionRecord>())
                .Where(e => e != null && (!e.CanonicalId.HasValue || e.CanonicalId.Value == e.Id))
                .GroupBy(e => e.Id)
                .Select(g => g.First())
                .OrderBy(e => e.Id)
                .Select(e => BuildEdition(e, record, bookUrl))
                .ToList();

            var featured = (record.Series ?? new List<HardcoverBookSeriesRecord>())
                .Where(s => s != null && !(series != null && series.TryGetValue(s.SeriesId, out var named) && PlaceOnlySeriesName.IsMatch(named?.Name ?? string.Empty)))
                .OrderByDescending(s => s.Featured)
                .ThenBy(s => s.SeriesId)
                .FirstOrDefault();

            HardcoverSeriesRecord featuredSeries = null;
            if (featured != null)
            {
                series?.TryGetValue(featured.SeriesId, out featuredSeries);
            }

            var popular = (record.Editions ?? new List<HardcoverEditionRecord>())
                .Where(e => !string.IsNullOrWhiteSpace(e.LanguageCode2) || !string.IsNullOrWhiteSpace(e.LanguageCode3))
                .OrderByDescending(e => e.UsersCount)
                .FirstOrDefault();

            var defaultAudio = record.DefaultAudioEditionId.HasValue
                ? record.Editions?.FirstOrDefault(e => e.Id == record.DefaultAudioEditionId.Value)
                : null;

            var hardcoverIds = new List<string> { workId };
            foreach (var alias in aliasIds ?? Enumerable.Empty<int>())
            {
                var aliasId = WorkId(alias);
                if (!hardcoverIds.Contains(aliasId))
                {
                    hardcoverIds.Add(aliasId);
                }
            }

            var book = new V5Book
            {
                Id = workId,
                BaseBookId = workId,
                HardcoverBookId = workId,
                Title = record.Title,
                Subtitle = record.Subtitle,
                Slug = record.Slug,
                Description = record.Description,
                PublicationDate = ParseDate(record.ReleaseDate),
                PublicationYear = record.ReleaseYear ?? ParseDate(record.ReleaseDate)?.Year,
                LanguageCode = popular?.LanguageCode2 ?? popular?.LanguageCode3,
                LanguageName = popular?.LanguageName,
                SeriesName = featuredSeries?.Name,
                SeriesPosition = featured == null ? null : FormatPosition(featured.Position, featured.Details),
                RatingAverage = record.Rating ?? 0m,
                RatingCount = record.RatingsCount,
                TalearrReaders = record.UsersCount,
                PageCount = record.Pages,
                DurationSeconds = record.AudioSeconds ?? defaultAudio?.AudioSeconds,
                CoverUrl = record.ImageUrl,
                Genres = record.Genres?.ToList() ?? new List<string>(),
                Moods = record.Moods?.ToList() ?? new List<string>(),
                Publisher = editions.Select(e => e.Publisher).FirstOrDefault(p => !string.IsNullOrWhiteSpace(p)),
                HasAudiobook = editions.Any(e => e.ReadingFormatId == V5Audio),
                HasEbook = editions.Any(e => e.ReadingFormatId == V5Ebook),
                HasPhysical = editions.Any(e => e.ReadingFormatId == V5Physical),

                // Hardcover's compilation flags (books.compilation, book_series.compilation).
                // book_category_id 8 (Collection) is not used: a story collection is not an omnibus.
                IsOmnibus = record.Compilation || (record.Series?.Any(s => s.Compilation) ?? false),
                Editions = editions,
                Links = new Dictionary<string, string>(),
                ProviderUrls = new ProviderUrlMap()
            };

            book.ProviderIdsAllSnake["hc"] = hardcoverIds;

            if (bookUrl != null)
            {
                book.Links["hardcover"] = bookUrl;
                book.ProviderUrls.SetNormalized("hardcover", bookUrl);
            }

            return book;
        }

        internal static V5Edition BuildEdition(HardcoverEditionRecord record, HardcoverBookRecord book, string bookUrl)
        {
            var format = ToV5ReadingFormat(record.ReadingFormatId, record.EditionFormat);
            var asin = string.IsNullOrWhiteSpace(record.Asin) ? null : record.Asin.Trim().ToUpperInvariant();

            var edition = new V5Edition
            {
                Id = EditionId(record.Id),
                HardcoverEditionId = record.Id.ToString(CultureInfo.InvariantCulture),
                ReadingFormatId = format,
                Format = FormatName(format),
                EditionFormat = record.EditionFormat,
                EditionInfo = record.EditionInformation,
                Title = string.IsNullOrWhiteSpace(record.Title) ? book?.Title : record.Title,
                Subtitle = record.Subtitle,
                Language = record.LanguageCode3 ?? record.LanguageCode2,
                LanguageCode = record.LanguageCode2,
                Isbn10 = Clean(record.Isbn10),
                Isbn13 = Clean(record.Isbn13),
                Asin = asin,
                Asins = asin == null ? new List<string>() : new List<string> { asin },
                DurationSeconds = record.AudioSeconds,
                Publisher = record.Publisher,
                PublicationDate = ParseDate(record.ReleaseDate),
                PageCount = record.Pages,
                CoverUrl = record.ImageUrl ?? book?.ImageUrl,
                RatingAverage = record.Rating ?? 0m,

                // Editions have no ratings_count on Hardcover; users_count (readers who shelved
                // this edition) stands in as the popularity signal edition selection ranks by.
                RatingCount = record.UsersCount,
                ProviderUrls = new ProviderUrlMap()
            };

            var order = 0;
            foreach (var narrator in (record.Contributors ?? new List<HardcoverContributorRecord>())
                         .Where(c => string.Equals(c.Contribution?.Trim(), "Narrator", StringComparison.OrdinalIgnoreCase)))
            {
                edition.Narrators.Add(new V5NarratorCredit
                {
                    Name = narrator.Name,
                    HardcoverNarratorId = narrator.AuthorId.HasValue ? $"hc:{narrator.AuthorId.Value}" : null,
                    Order = order,
                    IsPrimary = order == 0,
                    Role = "Narrator"
                });
                edition.NarratorNames.Add(narrator.Name);
                order++;
            }

            if (bookUrl != null)
            {
                edition.ProviderUrls.SetNormalized("hardcover", $"{bookUrl}/editions/{record.Id}");
            }

            return edition;
        }

        internal static List<V5Series> BuildSeries(HardcoverAuthorCatalog catalog)
        {
            var result = new List<V5Series>();
            var books = catalog.Books ?? new List<HardcoverBookRecord>();

            foreach (var seriesRecord in (catalog.Series ?? new Dictionary<int, HardcoverSeriesRecord>()).Values.OrderBy(s => s.Id))
            {
                if (string.IsNullOrWhiteSpace(seriesRecord.Name) || PlaceOnlySeriesName.IsMatch(seriesRecord.Name))
                {
                    continue;
                }

                var members = books
                    .SelectMany(b => (b.Series ?? new List<HardcoverBookSeriesRecord>())
                        .Where(s => s.SeriesId == seriesRecord.Id)
                        .Select(s => (Book: b, Link: s)))
                    .OrderBy(m => m.Link.Position ?? decimal.MaxValue)
                    .ThenBy(m => m.Book.Id)
                    .ToList();

                var id = SeriesId(seriesRecord.Id);
                var v5Series = new V5Series
                {
                    Id = id,
                    HardcoverSeriesId = id,
                    Name = seriesRecord.Name,
                    Description = seriesRecord.Description,
                    SeriesType = "main",
                    TotalBooks = seriesRecord.BooksCount,
                    PrimaryBooks = seriesRecord.PrimaryBooksCount ?? members.Count(m => IsPrimarySlot(m.Link)),
                    Numbered = members.Any(m => m.Link.Position.HasValue),
                    ProviderUrls = new ProviderUrlMap()
                };

                if (!string.IsNullOrWhiteSpace(seriesRecord.Slug))
                {
                    var url = $"{SiteUrl}/series/{seriesRecord.Slug}";
                    v5Series.ProviderUrls.SetNormalized("hardcover", url);
                    v5Series.Links["hardcover"] = url;
                }

                foreach (var member in members)
                {
                    v5Series.Books.Add(new V5SeriesBook
                    {
                        BookId = WorkId(member.Book.Id),
                        Title = member.Book.Title,
                        Position = FormatPosition(member.Link.Position, member.Link.Details),
                        CoverUrl = member.Book.ImageUrl,
                        IsPrimary = IsPrimarySlot(member.Link)
                    });
                }

                result.Add(v5Series);
            }

            return result;
        }

        // Talearr #29: Hardcover can hold one series several times for an author ("Baldwin's
        // Legacy" as hc:56800 with books 1, 4, 5, 6, hc:202294 with 1 and 3, and hc:315403 with
        // only the boxed set), which showed as three groups of the same name, the boxed set alone
        // in one of them. Series whose names match (TalearrAudibleMerge.SeriesNameKey) are one
        // series: the one with the most books keeps its id and takes the others' books it does
        // not list yet.
        internal static void JoinSameNameSeries(List<V5Series> series)
        {
            if (series == null || series.Count < 2)
            {
                return;
            }

            var groups = series
                .Where(s => s != null)
                .GroupBy(s => TalearrAudibleMerge.SeriesNameKey(s.Name))
                .Where(g => g.Key.Length > 0 && g.Count() > 1)
                .ToList();

            foreach (var group in groups)
            {
                var ordered = group
                    .OrderByDescending(s => s.Books?.Count ?? 0)
                    .ThenBy(s => s.Id, StringComparer.Ordinal)
                    .ToList();
                var kept = ordered[0];
                kept.Books ??= new List<V5SeriesBook>();

                foreach (var other in ordered.Skip(1))
                {
                    foreach (var member in other.Books ?? new List<V5SeriesBook>())
                    {
                        if (member?.BookId != null && kept.Books.All(k => k?.BookId != member.BookId))
                        {
                            kept.Books.Add(member);
                        }
                    }

                    kept.Numbered |= other.Numbered;
                    series.Remove(other);
                }

                kept.TotalBooks = Math.Max(kept.TotalBooks, kept.Books.Count);
                kept.PrimaryBooks = Math.Max(kept.PrimaryBooks, kept.Books.Count(m => m.IsPrimary == true));
            }
        }

        // A main entry: a whole-number position that is not a compilation. Novellas sit at
        // fractional positions (1.5) on Hardcover; unnumbered companions have none.
        internal static bool IsPrimarySlot(HardcoverBookSeriesRecord link)
        {
            return link != null && !link.Compilation && link.Position.HasValue && decimal.Truncate(link.Position.Value) == link.Position.Value;
        }

        private static string FirstIdentifier(HardcoverAuthorRecord record, string key)
        {
            return record?.Identifiers != null && record.Identifiers.TryGetValue(key, out var values)
                ? values?.FirstOrDefault(v => !string.IsNullOrWhiteSpace(v))?.Trim()
                : null;
        }

        private static string Clean(string isbn)
        {
            if (string.IsNullOrWhiteSpace(isbn))
            {
                return null;
            }

            var cleaned = new string(isbn.Where(c => char.IsDigit(c) || c == 'X' || c == 'x').ToArray()).ToUpperInvariant();
            return cleaned.Length == 0 ? null : cleaned;
        }

        internal static DateTime? ParseDate(string value)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                return null;
            }

            var formats = new[] { "yyyy-MM-dd", "yyyy-MM", "yyyy" };
            if (DateTime.TryParseExact(value.Trim(), formats, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var parsed))
            {
                return DateTime.SpecifyKind(parsed, DateTimeKind.Utc);
            }

            return DateTime.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out parsed)
                ? DateTime.SpecifyKind(parsed, DateTimeKind.Utc)
                : null;
        }
    }
}
