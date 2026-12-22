using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;
using NLog;
using NzbDrone.Common.Http;
using NzbDrone.Core.Books;
using NzbDrone.Core.MediaCover;
using NzbDrone.Core.Talearr.Metadata;
using NzbDrone.Core.Talearr.MetadataFallback;
using NzbDrone.Core.Talearr.Recordings;

namespace NzbDrone.Core.Talearr.Covers
{
    public sealed class TalearrCoverOption
    {
        // What is saved when this cover is picked.
        public string Url { get; set; }

        // A smaller version for the list.
        public string PreviewUrl { get; set; }
        public string SourceName { get; set; }
        public string Title { get; set; }
        public string Author { get; set; }
    }

    public sealed class TalearrCoverSearchResult
    {
        public string Term { get; set; }
        public List<TalearrCoverOption> Covers { get; } = new List<TalearrCoverOption>();
        public List<string> FailedSources { get; } = new List<string>();
    }

    public interface ITalearrCoverSearchService
    {
        // Covers for a book: its own editions first, then the outside sources. An empty term
        // searches for the book's title and author.
        TalearrCoverSearchResult Search(Book book, string authorName, string term);
    }

    // Talearr: where the Change Cover window gets its covers. Audiobooks: Audible and Apple Books,
    // with Apple's ebook covers too, because the audiobook art of an Audible exclusive has the
    // Audible banner in both stores. Ebooks: Apple Books and Open Library. Only asked when someone
    // opens the window or searches in it.
    public class TalearrCoverSearchService : ITalearrCoverSearchService
    {
        public const string EditionsName = "This book's editions";
        public const string AudibleName = "Audible";
        public const string AppleAudiobooksName = "Apple Books audiobooks";
        public const string AppleEbooksName = "Apple Books ebooks";
        public const string OpenLibraryName = "Open Library";

        private const int MaxPerSource = 18;
        private const int MaxEditionCovers = 30;

        private static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(15);
        private static readonly Regex BracketsRegex = new Regex(@"\s*[\(\[][^\)\]]*[\)\]]", RegexOptions.Compiled);
        private static readonly Regex AppleSizeRegex = new Regex(@"/\d+x\d+bb\.(?:jpg|png)$", RegexOptions.Compiled);
        private static readonly Regex AudibleSizeRegex = new Regex(@"\._SL\d+_(?=\.)", RegexOptions.Compiled);

        private readonly ITalearrAudibleClient _audible;
        private readonly IOpenLibraryClient _openLibrary;
        private readonly IHttpClient _httpClient;
        private readonly ITalearrRecordingsSettingsService _recordingsSettings;
        private readonly Logger _logger;

        public TalearrCoverSearchService(ITalearrAudibleClient audible,
                                         IOpenLibraryClient openLibrary,
                                         IHttpClient httpClient,
                                         ITalearrRecordingsSettingsService recordingsSettings,
                                         Logger logger)
        {
            _audible = audible;
            _openLibrary = openLibrary;
            _httpClient = httpClient;
            _recordingsSettings = recordingsSettings;
            _logger = logger;
        }

        public TalearrCoverSearchResult Search(Book book, string authorName, string term)
        {
            var isDefault = string.IsNullOrWhiteSpace(term);
            var result = new TalearrCoverSearchResult { Term = isDefault ? DefaultTerm(book, authorName) : term.Trim() };
            var isAudiobook = book.MediaType == BookMediaType.Audiobook;
            var marketplace = TalearrRecordingsSettingsService.Resolve(_recordingsSettings).Marketplace;

            var sources = new List<(string Name, Func<List<TalearrCoverOption>> Find)>();
            if (isAudiobook)
            {
                sources.Add((AudibleName, () => FromAudible(marketplace, result.Term)));
                sources.Add((AppleAudiobooksName, () => FromApple(marketplace, result.Term, true)));
            }

            sources.Add((AppleEbooksName, () => FromApple(marketplace, result.Term, false)));

            if (!isAudiobook)
            {
                sources.Add((OpenLibraryName, () => FromOpenLibrary(result.Term)));
            }

            var searches = sources.Select(s => (s.Name, Task: Task.Run(s.Find))).ToList();
            var found = FromEditions(book);

            foreach (var (name, task) in searches)
            {
                try
                {
                    var covers = task.GetAwaiter().GetResult();
                    found.AddRange((isDefault ? ByAuthor(covers, authorName) : covers).Take(MaxPerSource));
                }
                catch (Exception ex)
                {
                    _logger.Debug(ex, "Talearr: cover search on {0} failed for '{1}'", name, result.Term);
                    result.FailedSources.Add(name);
                }
            }

            result.Covers.AddRange(found
                .Where(c => !MediaCoverRendition.IsKnownPlaceholderImageUrl(c.Url))
                .DistinctBy(c => c.Url, StringComparer.OrdinalIgnoreCase));

            return result;
        }

        public static string DefaultTerm(Book book, string authorName)
        {
            var title = BracketsRegex.Replace(book?.Title ?? string.Empty, string.Empty).Trim();
            return $"{title} {authorName}".Trim();
        }

        private static List<TalearrCoverOption> FromEditions(Book book)
        {
            return (book.Editions ?? new List<Edition>())
                .Where(e => e != null)
                .OrderByDescending(e => e.Monitored)
                .ThenBy(e => e.Id)
                .SelectMany(e => TalearrSidecarCover.BuildCandidates(null, e, null, false)
                    .GroupBy(c => c.ListedUrl)
                    .Select(g => new TalearrCoverOption
                    {
                        Url = g.First().Url,
                        PreviewUrl = g.Key,
                        SourceName = EditionsName,
                        Title = e.Title,
                        Author = e.Publisher
                    }))
                .DistinctBy(c => c.Url, StringComparer.OrdinalIgnoreCase)
                .Take(MaxEditionCovers)
                .ToList();
        }

        private List<TalearrCoverOption> FromAudible(string marketplace, string term)
        {
            var page = _audible.SearchKeywords(marketplace, term, largeImages: true);
            if (!page.Answered)
            {
                throw new InvalidOperationException("Audible did not answer");
            }

            return page.Items
                .Where(i => !string.IsNullOrWhiteSpace(i.ImageUrl))
                .Select(i => new TalearrCoverOption
                {
                    Url = i.ImageUrl,
                    PreviewUrl = AudibleSizeRegex.Replace(i.ImageUrl, "._SL300_"),
                    SourceName = AudibleName,
                    Title = i.Title,
                    Author = string.Join(", ", i.Authors)
                })
                .ToList();
        }

        private List<TalearrCoverOption> FromApple(string marketplace, string term, bool isAudiobook)
        {
            var country = TalearrAudibleMarketplaces.Get(marketplace).Code;
            var request = new HttpRequest("https://itunes.apple.com/search" +
                                          $"?term={Uri.EscapeDataString(term)}" +
                                          $"&media={(isAudiobook ? "audiobook" : "ebook")}" +
                                          $"&country={(country == "uk" ? "gb" : country)}&limit=25")
            {
                RequestTimeout = RequestTimeout
            };

            var results = JObject.Parse(_httpClient.Get(request).Content)["results"] as JArray ?? new JArray();

            return results
                .Select(r => (Item: r, Art: (string)r["artworkUrl100"]))
                .Where(r => r.Art != null && AppleSizeRegex.IsMatch(r.Art))
                .Select(r => new TalearrCoverOption
                {
                    // Apple returns the size asked for, up to the size it holds.
                    Url = AppleSizeRegex.Replace(r.Art, "/3000x3000bb.jpg"),
                    PreviewUrl = AppleSizeRegex.Replace(r.Art, "/300x300bb.jpg"),
                    SourceName = isAudiobook ? AppleAudiobooksName : AppleEbooksName,
                    Title = (string)(r.Item["collectionName"] ?? r.Item["trackName"]),
                    Author = (string)r.Item["artistName"]
                })
                .ToList();
        }

        private List<TalearrCoverOption> FromOpenLibrary(string term)
        {
            return _openLibrary.SearchWorks(term)
                .Where(w => OpenLibraryClient.CoverUrl(w.CoverId) != null)
                .Select(w => new TalearrCoverOption
                {
                    Url = OpenLibraryClient.CoverUrl(w.CoverId),
                    PreviewUrl = OpenLibraryClient.CoverUrl(w.CoverId).Replace("-L.jpg", "-M.jpg", StringComparison.Ordinal),
                    SourceName = OpenLibraryName,
                    Title = w.Title,
                    Author = string.Join(", ", w.AuthorNames)
                })
                .ToList();
        }

        // Only the author's own books when the source has any, else everything it found.
        private static List<TalearrCoverOption> ByAuthor(List<TalearrCoverOption> covers, string authorName)
        {
            var lastName = authorName?.Split(' ', StringSplitOptions.RemoveEmptyEntries).LastOrDefault();
            if (lastName == null)
            {
                return covers;
            }

            var own = covers.Where(c => c.Author?.Contains(lastName, StringComparison.OrdinalIgnoreCase) == true).ToList();
            return own.Count > 0 ? own : covers;
        }
    }
}
