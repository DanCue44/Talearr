using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using NLog;
using NzbDrone.Common.Instrumentation.Extensions;
using NzbDrone.Core.Books;
using NzbDrone.Core.Books.Events;
using NzbDrone.Core.IndexerSearch;
using NzbDrone.Core.MediaFiles;
using NzbDrone.Core.Messaging.Commands;
using NzbDrone.Core.Messaging.Events;
using NzbDrone.Core.Talearr.AudiobookOnly;
using NzbDrone.Core.Talearr.GrabPolicy;
using NzbDrone.Core.Talearr.Recordings;
using NzbDrone.Core.Talearr.SharedCopies;

namespace NzbDrone.Core.Talearr.SeriesMonitoring
{
    public interface ITalearrSeriesMonitorService
    {
        List<TalearrSeriesSummary> GetSeries(bool monitoredOnly = false);
        TalearrSeriesDetail GetDetail(int seriesId);
        TalearrSeriesDetail SetRule(int seriesId, TalearrSeriesRuleRequest request);
        TalearrSeriesApplyResult Apply(int seriesId);
        TalearrSeriesDetail EnableAuthors(int seriesId, string format);
        List<TalearrSeriesApplyResult> ApplyAll(int? authorId = null);
    }

    // Talearr: monitor a series (docs/TALEARR_SERIES.md). A rule says which formats of the series'
    // books Talearr wants; applying it monitors every book of the series in those formats that the
    // rule has not acted on before and searches for the new ones. New books reach the series through
    // the normal author refresh, which ends with AuthorRefreshCompleteEvent, so the rule is applied
    // again after every refresh and on a schedule.
    //
    // A rule only ever turns monitoring on, once per book and format: a book you unmonitor later
    // stays unmonitored, and removing a rule changes no book. It touches the primary row of each
    // format only; additional recordings (Talearr recordings) keep their own monitoring. Grabs go
    // through the normal search, so the grab policy (abridged, bundles, retries) applies as usual.
    public class TalearrSeriesMonitorService : ITalearrSeriesMonitorService,
                                               IExecute<ApplySeriesMonitoringCommand>,
                                               IHandleAsync<AuthorRefreshCompleteEvent>,
                                               IHandleAsync<SeriesRefreshCompleteEvent>
    {
        private static readonly Regex RangePositionRegex = new Regex(@"^\s*\d+(?:\.\d+)?\s*(?:-|–|&|,|to)\s*\d+", RegexOptions.Compiled | RegexOptions.IgnoreCase);
        private static readonly Regex FirstNumberRegex = new Regex(@"\d+(?:[.,]\d+)?", RegexOptions.Compiled);

        private readonly ISeriesService _seriesService;
        private readonly ISeriesBookLinkService _linkService;
        private readonly IBookService _bookService;
        private readonly IAuthorService _authorService;
        private readonly IMediaFileService _mediaFileService;
        private readonly ITalearrSeriesRuleStore _store;
        private readonly ITalearrGrabPolicyService _grabPolicyService;
        private readonly IManageCommandQueue _commandQueueManager;
        private readonly Logger _logger;
        private readonly object _applyLock = new object();
        private readonly ITalearrAudiobookOnlyService _audiobookOnly;
        private readonly ITalearrSharedCopyService _sharedCopies;

        public TalearrSeriesMonitorService(ISeriesService seriesService,
                                           ISeriesBookLinkService linkService,
                                           IBookService bookService,
                                           IAuthorService authorService,
                                           IMediaFileService mediaFileService,
                                           ITalearrSeriesRuleStore store,
                                           ITalearrGrabPolicyService grabPolicyService,
                                           IManageCommandQueue commandQueueManager,
                                           Logger logger,
                                           ITalearrAudiobookOnlyService audiobookOnly = null,
                                           ITalearrSharedCopyService sharedCopies = null)
        {
            _audiobookOnly = audiobookOnly;
            _sharedCopies = sharedCopies;
            _seriesService = seriesService;
            _linkService = linkService;
            _bookService = bookService;
            _authorService = authorService;
            _mediaFileService = mediaFileService;
            _store = store;
            _grabPolicyService = grabPolicyService;
            _commandQueueManager = commandQueueManager;
            _logger = logger;
        }

        // One identity per series across its media type rows (Chaptarr keeps an audiobook and an
        // ebook row per series): the provider series id, else the base series id, else the title.
        public static string KeyOf(Series series)
        {
            return series == null ? null : KeysOf(series)[0];
        }

        // Every identity a row answers to, best first. The two rows of a series do not always carry
        // the same ids (the audiobook row has a Goodreads and a Hardcover id, the ebook row only
        // the Hardcover one), so rows that share any of them are one series (GroupRows).
        public static List<string> KeysOf(Series series)
        {
            var keys = new List<string>();
            if (series == null)
            {
                return keys;
            }

            var ids = new[]
            {
                Prefixed("gr", series.GoodreadsSeriesId),
                Prefixed("hc", series.HardcoverSeriesId),
                Prefixed("ol", series.OpenLibrarySeriesId),
                Prefixed("base", series.BaseSeriesId)
            };

            foreach (var id in ids)
            {
                if (id != null && !keys.Contains(id, StringComparer.OrdinalIgnoreCase))
                {
                    keys.Add(id);
                }
            }

            if (keys.Count == 0)
            {
                var title = Regex.Replace((series.Title ?? string.Empty).ToLowerInvariant(), @"[^\p{L}\p{N}]+", "-").Trim('-');
                keys.Add(title.Length == 0 ? "id:" + series.Id.ToString(CultureInfo.InvariantCulture) : "title:" + title);
            }

            return keys;
        }

        // The rows of every series: rows that share an id are one series, also through a third row.
        // A series is known by the best of its ids (Key); a rule stored under another of them
        // (Keys) still belongs to it.
        public static List<TalearrSeriesGroup> GroupRows(IEnumerable<Series> all)
        {
            var byKey = new Dictionary<string, TalearrSeriesGroup>(StringComparer.OrdinalIgnoreCase);
            var groups = new List<TalearrSeriesGroup>();

            foreach (var row in (all ?? Enumerable.Empty<Series>()).Where(s => s != null && !s.IsNarratorVariant).OrderBy(s => s.Id))
            {
                var keys = KeysOf(row);
                TalearrSeriesGroup group = null;

                foreach (var key in keys)
                {
                    if (!byKey.TryGetValue(key, out var found) || found == group)
                    {
                        continue;
                    }

                    if (group == null)
                    {
                        group = found;
                        continue;
                    }

                    // This row ties two groups together.
                    group.Rows.AddRange(found.Rows);
                    foreach (var moved in found.Keys)
                    {
                        group.Keys.Add(moved);
                        byKey[moved] = group;
                    }

                    groups.Remove(found);
                }

                if (group == null)
                {
                    group = new TalearrSeriesGroup();
                    groups.Add(group);
                }

                group.Rows.Add(row);
                foreach (var key in keys.Where(k => !byKey.ContainsKey(k)))
                {
                    byKey[key] = group;
                    group.Keys.Add(key);
                }
            }

            foreach (var group in groups)
            {
                group.Keys = group.Keys.OrderBy(KeyRank).ThenBy(k => k, StringComparer.Ordinal).ToList();
                group.Key = group.Keys[0];
                group.Rows = group.Rows.OrderBy(r => r.MediaType).ThenBy(r => r.Id).ToList();
            }

            return groups;
        }

        private static int KeyRank(string key)
        {
            var prefix = key.Substring(0, Math.Max(0, key.IndexOf(':')));
            return prefix switch
            {
                "gr" => 0,
                "hc" => 1,
                "ol" => 2,
                "title" => 4,
                "id" => 5,
                _ => 3
            };
        }

        // Two rules for one series (set while its rows were listed as two series) act as one:
        // every format either wants, and everything either has already done.
        public static TalearrSeriesRule MergeRules(IReadOnlyList<TalearrSeriesRule> rules)
        {
            var first = rules[0];
            var merged = new TalearrSeriesRule
            {
                SeriesKey = first.SeriesKey,
                Title = rules.Select(r => r.Title).FirstOrDefault(t => !string.IsNullOrWhiteSpace(t)),
                Audiobook = rules.Any(r => r.Audiobook),
                Ebook = rules.Any(r => r.Ebook),
                SearchOnAdd = rules.Any(r => r.SearchOnAdd),
                IncludeExtras = rules.Any(r => r.IncludeExtras),
                AddedAt = rules.Min(r => r.AddedAt),
                LastAppliedAt = rules.Max(r => r.LastAppliedAt),
                LastResult = rules.OrderByDescending(r => r.LastAppliedAt ?? DateTime.MinValue).Select(r => r.LastResult).FirstOrDefault()
            };

            foreach (var format in TalearrSeriesFormats.All)
            {
                var handled = rules.Where(r => r.Wants(format)).SelectMany(r => r.Handled.TryGetValue(format, out var list) ? list : new List<string>()).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                if (handled.Any())
                {
                    merged.Handled[format] = handled;
                }

                var pending = rules.Where(r => r.Wants(format)).SelectMany(r => r.PendingSearch.TryGetValue(format, out var list) ? list : new List<string>()).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                if (pending.Any())
                {
                    merged.PendingSearch[format] = pending;
                }
            }

            return merged;
        }

        public static decimal? SortPositionOf(string position)
        {
            if (string.IsNullOrWhiteSpace(position))
            {
                return null;
            }

            var match = FirstNumberRegex.Match(position);
            return match.Success && decimal.TryParse(match.Value.Replace(',', '.'), NumberStyles.Number, CultureInfo.InvariantCulture, out var value)
                ? value
                : null;
        }

        public static bool IsBundleEntry(Book book, string position)
        {
            return (book?.IsOmnibus ?? false) ||
                   (!string.IsNullOrWhiteSpace(position) && RangePositionRegex.IsMatch(position)) ||
                   TalearrBundleDetector.LooksLikeBundleTitle(book?.Title);
        }

        // Talearr #40: a novel made of novellas is marked as an omnibus by the metadata ("The Human
        // Division", Old Man's War 5) but is a book of the series: it has one whole place to
        // itself. A box set names several places, says so in its title, or shares the place of the
        // first book it holds.
        public static bool IsOwnPlace(Book book, string position, IEnumerable<string> otherPositions)
        {
            var sort = SortPositionOf(position);

            return sort.HasValue && sort.Value == decimal.Truncate(sort.Value) &&
                   !RangePositionRegex.IsMatch(position) &&
                   !TalearrBundleDetector.LooksLikeBundleTitle(book?.Title) &&
                   !(otherPositions ?? Enumerable.Empty<string>()).Any(p => SortPositionOf(p) == sort);
        }

        public static bool IsExtraEntry(bool isPrimary, string position)
        {
            if (!isPrimary)
            {
                return true;
            }

            var sort = SortPositionOf(position);
            return sort.HasValue && sort.Value != decimal.Truncate(sort.Value);
        }

        public List<TalearrSeriesSummary> GetSeries(bool monitoredOnly = false)
        {
            var rules = _store.All().ToDictionary(r => r.SeriesKey, StringComparer.OrdinalIgnoreCase);
            var groups = GroupRows(_seriesService.GetAllSeries());

            var result = new List<TalearrSeriesSummary>();
            var authorBooks = new Dictionary<int, List<Book>>();
            foreach (var group in groups)
            {
                var rule = RuleOf(group, key => rules.TryGetValue(key, out var stored) ? stored : null);
                if (monitoredOnly && rule == null)
                {
                    continue;
                }

                var entries = VisibleEntries(BuildEntries(group.Rows, rule, authorBooks));
                result.Add(Summarize(group.Key, group.Rows, entries, rule));
            }

            return result.OrderBy(s => s.Title, StringComparer.OrdinalIgnoreCase).ToList();
        }

        public TalearrSeriesDetail GetDetail(int seriesId)
        {
            var group = GroupFor(seriesId);
            if (group == null)
            {
                return null;
            }

            var rows = group.Rows;
            var rule = RuleOf(group, _store.Get);
            var entries = VisibleEntries(BuildEntries(rows, rule));

            return new TalearrSeriesDetail
            {
                Series = Summarize(group.Key, rows, entries, rule),
                Description = rows.Select(r => r.Description).FirstOrDefault(d => !string.IsNullOrWhiteSpace(d)),
                AllowBundles = TalearrGrabPolicyService.Resolve(_grabPolicyService).AllowBundles,
                Entries = entries
            };
        }

        public TalearrSeriesDetail SetRule(int seriesId, TalearrSeriesRuleRequest request)
        {
            var group = GroupFor(seriesId);
            if (group == null)
            {
                return null;
            }

            request ??= new TalearrSeriesRuleRequest();
            var rows = group.Rows;

            lock (_applyLock)
            {
                var rule = StoredRuleOf(group);

                if (!request.Audiobook && !request.Ebook)
                {
                    if (rule != null)
                    {
                        _store.Remove(rule.SeriesKey);
                        _logger.Info("Talearr: stopped monitoring series '{0}'. Books keep their current monitoring.", rule.Title);
                    }

                    return GetDetail(seriesId);
                }

                rule ??= new TalearrSeriesRule { SeriesKey = group.Key, AddedAt = DateTime.UtcNow };
                rule.Title = TitleOf(rows);

                foreach (var format in TalearrSeriesFormats.All)
                {
                    var wanted = format == TalearrSeriesFormats.Audiobook ? request.Audiobook : request.Ebook;
                    if (!wanted)
                    {
                        // Turning a format off forgets what the rule did for it; turning it on again
                        // starts over for that format.
                        rule.Handled.Remove(format);
                        rule.PendingSearch.Remove(format);
                    }
                }

                rule.Audiobook = request.Audiobook;
                rule.Ebook = request.Ebook;
                rule.SearchOnAdd = request.SearchOnAdd ?? rule.SearchOnAdd;
                rule.IncludeExtras = request.IncludeExtras ?? rule.IncludeExtras;

                _store.Save(rule);
                _logger.Info("Talearr: monitoring series '{0}' for {1}", rule.Title, DescribeFormats(rule));

                ApplyRule(rule, rows);
            }

            return GetDetail(seriesId);
        }

        public TalearrSeriesApplyResult Apply(int seriesId)
        {
            var group = GroupFor(seriesId);
            if (group == null)
            {
                return null;
            }

            lock (_applyLock)
            {
                var rule = StoredRuleOf(group);
                return rule == null ? null : ApplyRule(rule, group.Rows);
            }
        }

        // Turns the format on for the authors of the series' books whose format side is off (the
        // same switch as the author's edit dialog). Only the author gate changes: no other book of
        // the author is monitored, and "monitor new items" is left as it is.
        public TalearrSeriesDetail EnableAuthors(int seriesId, string format)
        {
            var group = GroupFor(seriesId);
            if (group == null)
            {
                return null;
            }

            var rows = group.Rows;
            var isAudiobook = string.Equals(format, TalearrSeriesFormats.Audiobook, StringComparison.OrdinalIgnoreCase);
            if (!isAudiobook && !string.Equals(format, TalearrSeriesFormats.Ebook, StringComparison.OrdinalIgnoreCase))
            {
                throw new ArgumentException("format must be audiobook or ebook", nameof(format));
            }

            var mediaType = isAudiobook ? BookMediaType.Audiobook : BookMediaType.Ebook;

            lock (_applyLock)
            {
                var rule = StoredRuleOf(group);
                var entries = BuildEntries(rows, rule);

                // The author of the row the state is about, which for a book by two authors need
                // not be the one the entry is listed under. A book with a file waits for nobody.
                var authorIds = entries
                    .Where(e => e.SkipReason == null)
                    .Select(e => isAudiobook ? e.Audiobook : e.Ebook)
                    .Where(state => state is { BookId: not null, AuthorMonitored: false, HasFiles: false })
                    .Select(state => state.AuthorId)
                    .Where(id => id > 0)
                    .Distinct()
                    .ToList();

                foreach (var authorId in authorIds)
                {
                    var author = _authorService.GetAuthor(authorId);
                    if (author != null && author.ApplyMediaTypeMonitoringSettings(mediaType, true, null))
                    {
                        _authorService.UpdateAuthor(author);
                        _logger.Info("Talearr: {0} monitoring turned on for author '{1}' from series '{2}'", isAudiobook ? "Audiobook" : "Ebook", author.Name, TitleOf(rows));
                    }
                }

                if (rule != null)
                {
                    ApplyRule(rule, rows);
                }
            }

            return GetDetail(seriesId);
        }

        public List<TalearrSeriesApplyResult> ApplyAll(int? authorId = null)
        {
            var rules = _store.All();
            if (!rules.Any())
            {
                return new List<TalearrSeriesApplyResult>();
            }

            var groups = new Dictionary<string, TalearrSeriesGroup>(StringComparer.OrdinalIgnoreCase);
            foreach (var group in GroupRows(_seriesService.GetAllSeries()))
            {
                foreach (var key in group.Keys)
                {
                    groups[key] = group;
                }
            }

            var results = new List<TalearrSeriesApplyResult>();
            var done = new HashSet<TalearrSeriesGroup>();

            lock (_applyLock)
            {
                foreach (var stored in rules)
                {
                    // A series with two rules is applied once, as one rule.
                    if (!groups.TryGetValue(stored.SeriesKey, out var group) || done.Contains(group))
                    {
                        continue;
                    }

                    if (authorId.HasValue && !TouchesAuthor(group.Rows, authorId.Value))
                    {
                        continue;
                    }

                    done.Add(group);

                    try
                    {
                        // Re-read under the lock: the rule may have changed since All().
                        var rule = StoredRuleOf(group) ?? stored;
                        results.Add(ApplyRule(rule, group.Rows));
                    }
                    catch (Exception ex)
                    {
                        _logger.Warn(ex, "Talearr: unable to apply series monitoring for '{0}'", stored.Title);
                    }
                }
            }

            return results;
        }

        public void Execute(ApplySeriesMonitoringCommand message)
        {
            var results = ApplyAll(message.AuthorId);
            var newly = results.Sum(r => r.Monitored);
            if (newly > 0)
            {
                _logger.ProgressInfo("Series monitoring: {0} books newly monitored across {1} series", newly, results.Count(r => r.Monitored > 0));
            }
        }

        public void HandleAsync(AuthorRefreshCompleteEvent message)
        {
            QueueFor(message?.Author?.Id);
        }

        public void HandleAsync(SeriesRefreshCompleteEvent message)
        {
            QueueFor(null);
        }

        private void QueueFor(int? authorId)
        {
            try
            {
                if (!_store.All().Any())
                {
                    return;
                }

                _commandQueueManager.Push(new ApplySeriesMonitoringCommand { AuthorId = authorId }, CommandPriority.Low, CommandTrigger.Scheduled);
            }
            catch (Exception ex)
            {
                _logger.Debug(ex, "Talearr: unable to queue series monitoring");
            }
        }

        internal TalearrSeriesApplyResult ApplyRule(TalearrSeriesRule rule, List<Series> rows)
        {
            var result = new TalearrSeriesApplyResult { SeriesKey = rule.SeriesKey };
            var entries = BuildEntries(rows, rule);
            var toSearch = new List<int>();

            foreach (var format in TalearrSeriesFormats.All)
            {
                if (!rule.Wants(format))
                {
                    continue;
                }

                var handled = new HashSet<string>(rule.Handled.TryGetValue(format, out var list) ? list : new List<string>(), StringComparer.OrdinalIgnoreCase);
                var pending = new HashSet<string>(rule.PendingSearch.TryGetValue(format, out var waiting) ? waiting : new List<string>(), StringComparer.OrdinalIgnoreCase);
                var toMonitor = new List<(TalearrSeriesEntry Entry, TalearrSeriesFormatState State)>();

                // Books monitored while their author's format was off: search them once it is on.
                foreach (var entry in entries.Where(e => pending.Contains(e.BaseBookId)))
                {
                    var state = format == TalearrSeriesFormats.Audiobook ? entry.Audiobook : entry.Ebook;
                    if (state?.BookId == null || !state.Monitored || state.HasFiles)
                    {
                        pending.Remove(entry.BaseBookId);
                    }
                    else if (state.AuthorMonitored)
                    {
                        pending.Remove(entry.BaseBookId);
                        if (rule.SearchOnAdd)
                        {
                            toSearch.Add(state.BookId.Value);
                        }
                    }
                }

                pending.RemoveWhere(id => entries.All(e => !string.Equals(e.BaseBookId, id, StringComparison.OrdinalIgnoreCase)));

                foreach (var entry in entries)
                {
                    if (handled.Contains(entry.BaseBookId))
                    {
                        continue;
                    }

                    if (entry.SkipReason != null)
                    {
                        result.Skipped++;
                        continue;
                    }

                    var state = format == TalearrSeriesFormats.Audiobook ? entry.Audiobook : entry.Ebook;
                    if (state?.BookId == null)
                    {
                        // Not in the library in this format yet; the next refresh may add it.
                        result.NoEntry++;
                        continue;
                    }

                    toMonitor.Add((entry, state));
                }

                var newIds = toMonitor.Where(x => !x.State.AnyRowMonitored).Select(x => x.State.RuleBookId).Distinct().ToList();
                if (newIds.Any())
                {
                    _bookService.SetMonitoredForMediaType(newIds, format, true);
                }

                var now = newIds.Any()
                    ? (_bookService.GetBooks(newIds) ?? new List<Book>()).ToDictionary(b => b.Id)
                    : new Dictionary<int, Book>();

                foreach (var (entry, state) in toMonitor)
                {
                    if (!state.AnyRowMonitored)
                    {
                        if (!now.TryGetValue(state.RuleBookId, out var book) || !book.IsMonitoredForMediaType(format))
                        {
                            // Upstream refuses without a root folder for the format; try again later.
                            result.NotAllowed++;
                            continue;
                        }

                        result.Monitored++;
                    }
                    else
                    {
                        result.AlreadyMonitored++;
                    }

                    handled.Add(entry.BaseBookId);

                    if (!state.AuthorMonitored)
                    {
                        result.AuthorPaused++;
                        if (!state.HasFiles)
                        {
                            pending.Add(entry.BaseBookId);
                        }

                        continue;
                    }

                    if (rule.SearchOnAdd && !state.HasFiles)
                    {
                        toSearch.Add(state.BookId.Value);
                    }
                }

                rule.Handled[format] = handled.OrderBy(x => x, StringComparer.Ordinal).ToList();
                rule.PendingSearch[format] = pending.OrderBy(x => x, StringComparer.Ordinal).ToList();
            }

            toSearch = toSearch.Distinct().ToList();
            if (toSearch.Any())
            {
                _commandQueueManager.Push(new BookSearchCommand(toSearch), CommandPriority.Normal, CommandTrigger.Scheduled);
                result.Searched = toSearch.Count;
            }

            rule.Title = TitleOf(rows) ?? rule.Title;
            rule.LastAppliedAt = DateTime.UtcNow;
            rule.LastResult = result.Describe();
            _store.Save(rule);

            if (result.Monitored > 0 || result.Searched > 0)
            {
                _logger.Info("Talearr: series '{0}': {1}", rule.Title, rule.LastResult);
            }
            else
            {
                _logger.Debug("Talearr: series '{0}': {1}", rule.Title, rule.LastResult);
            }

            return result;
        }

        // Talearr: Audiobook Only (TalearrAudiobookOnly). The series page and the series list leave
        // out works with no known audiobook edition and show no ebook state; works with files stay.
        // Only the view: rules still act on every entry, so a work that gains an audiobook edition
        // is already monitored when it shows again.
        internal List<TalearrSeriesEntry> VisibleEntries(List<TalearrSeriesEntry> entries)
        {
            if (_audiobookOnly == null || entries == null || entries.Count == 0 || !_audiobookOnly.Enabled)
            {
                return entries;
            }

            var ids = entries
                .SelectMany(e => new[] { e.Audiobook?.BookId, e.Ebook?.BookId })
                .Where(id => id.HasValue)
                .Select(id => id.Value);
            var hidden = _audiobookOnly.HiddenBookIds(ids);

            bool Shown(TalearrSeriesFormatState state) => state?.BookId != null && !hidden.Contains(state.BookId.Value);

            var visible = new List<TalearrSeriesEntry>();
            foreach (var entry in entries)
            {
                if (!Shown(entry.Audiobook) && !Shown(entry.Ebook))
                {
                    continue;
                }

                if (entry.Audiobook?.BookId != null && !Shown(entry.Audiobook))
                {
                    entry.Audiobook = new TalearrSeriesFormatState { Format = TalearrSeriesFormats.Audiobook, Handled = entry.Audiobook.Handled };
                }

                if (entry.Ebook?.BookId != null && !Shown(entry.Ebook))
                {
                    entry.Ebook = new TalearrSeriesFormatState { Format = TalearrSeriesFormats.Ebook, Handled = entry.Ebook.Handled };
                }

                visible.Add(entry);
            }

            return visible;
        }

        internal List<TalearrSeriesEntry> BuildEntries(List<Series> rows, TalearrSeriesRule rule, Dictionary<int, List<Book>> authorBooks = null)
        {
            var links = rows
                .SelectMany(r => _linkService.GetLinksBySeries(r.Id) ?? new List<SeriesBookLink>())
                .Where(l => l != null && l.BookId > 0)
                .ToList();

            if (!links.Any())
            {
                return new List<TalearrSeriesEntry>();
            }

            var linkedBooks = (_bookService.GetBooks(links.Select(l => l.BookId).Distinct().ToList()) ?? new List<Book>())
                .ToDictionary(b => b.Id);

            var allowBundles = TalearrGrabPolicyService.Resolve(_grabPolicyService).AllowBundles;
            var authors = new Dictionary<int, Author>();
            var entries = new List<TalearrSeriesEntry>();

            var works = links
                .Where(l => linkedBooks.ContainsKey(l.BookId))
                .GroupBy(l => WorkKey(linkedBooks[l.BookId]), StringComparer.OrdinalIgnoreCase);

            authorBooks ??= new Dictionary<int, List<Book>>();
            var workRows = works.ToDictionary(
                w => w.Key,
                w => (Links: w.ToList(), Rows: RowsOfWork(w.Key, w.Select(l => linkedBooks[l.BookId]).ToList(), authorBooks)),
                StringComparer.OrdinalIgnoreCase);

            var withFiles = BooksWithFiles(workRows.Values.SelectMany(w => w.Rows).Select(b => b.Id).Distinct().ToList());
            var heldElsewhere = RowsHeldByOtherAuthors(workRows.Values.SelectMany(w => w.Rows), withFiles);

            var positions = workRows.ToDictionary(
                w => w.Key,
                w => w.Value.Links.Select(l => l.Position).FirstOrDefault(p => !string.IsNullOrWhiteSpace(p)),
                StringComparer.OrdinalIgnoreCase);

            foreach (var (workKey, (workLinks, rowsOfWork)) in workRows)
            {
                var display = rowsOfWork.FirstOrDefault(b => b.MediaType == BookMediaType.Ebook && !TalearrRecordingGroupService.IsCopySlug(b.TitleSlug)) ??
                              rowsOfWork.FirstOrDefault(b => !TalearrRecordingGroupService.IsCopySlug(b.TitleSlug)) ??
                              linkedBooks[workLinks.First().BookId];

                var position = positions[workKey];
                var isPrimary = workLinks.Any(l => l.IsPrimary);
                var isBundle = (IsBundleEntry(display, position) || rowsOfWork.Any(b => b.IsOmnibus)) &&
                               !IsOwnPlace(display, position, positions.Where(p => p.Key != workKey).Select(p => p.Value));
                var isExtra = IsExtraEntry(isPrimary, position);

                var entry = new TalearrSeriesEntry
                {
                    BaseBookId = workKey,
                    Title = display.Title,
                    AuthorId = display.AuthorId,
                    AuthorName = AuthorOf(display.AuthorId, authors)?.Name,
                    Position = position,
                    SortPosition = SortPositionOf(position),
                    IsPrimary = isPrimary,
                    IsBundle = isBundle,
                    IsExtra = isExtra,
                    SkipReason = isBundle && !allowBundles
                        ? "bundle"
                        : (isExtra && !(rule?.IncludeExtras ?? false) ? "extra" : null)
                };

                entry.Audiobook = FormatState(TalearrSeriesFormats.Audiobook, rowsOfWork, rule, workKey, authors, withFiles, heldElsewhere);
                entry.Ebook = FormatState(TalearrSeriesFormats.Ebook, rowsOfWork, rule, workKey, authors, withFiles, heldElsewhere);
                entries.Add(entry);
            }

            return entries
                .OrderBy(e => e.SortPosition ?? decimal.MaxValue)
                .ThenBy(e => e.Position, StringComparer.OrdinalIgnoreCase)
                .ThenBy(e => e.Title, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        // A book by two authors is one row under each of them, and its file belongs to one of the
        // rows. The state is that of the row with the file, else of a monitored one, else of the
        // oldest. The rule itself turns on only the oldest row, and only when no row is monitored yet.
        private TalearrSeriesFormatState FormatState(string format, List<Book> rowsOfWork, TalearrSeriesRule rule, string workKey, Dictionary<int, Author> authors, HashSet<int> withFiles, Dictionary<int, Book> heldElsewhere)
        {
            var mediaType = format == TalearrSeriesFormats.Audiobook ? BookMediaType.Audiobook : BookMediaType.Ebook;
            var ofFormat = rowsOfWork.Where(b => b.MediaType == mediaType).OrderBy(b => b.Id).ToList();
            var listings = ofFormat.Where(b => !TalearrRecordingGroupService.IsCopySlug(b.TitleSlug)).ToList();
            var held = listings.Where(b => heldElsewhere.ContainsKey(b.Id)).Select(b => heldElsewhere[b.Id]).ToList();
            var primary = listings.FirstOrDefault(b => withFiles.Contains(b.Id)) ??
                          held.FirstOrDefault() ??
                          listings.FirstOrDefault(b => b.IsMonitoredForMediaType(mediaType)) ??
                          listings.FirstOrDefault();
            var handled = rule != null && rule.Handled.TryGetValue(format, out var list) && list.Contains(workKey, StringComparer.OrdinalIgnoreCase);

            var state = new TalearrSeriesFormatState
            {
                Format = format,
                Handled = handled,

                // Another author's row of the book is not another recording of it.
                Copies = ofFormat.Count(b => primary == null || (b.Id != primary.Id && (b.AuthorId == primary.AuthorId || TalearrRecordingGroupService.IsCopySlug(b.TitleSlug))))
            };

            if (primary == null)
            {
                return state;
            }

            var author = AuthorOf(primary.AuthorId, authors);
            state.BookId = primary.Id;
            state.AuthorId = primary.AuthorId;
            state.AuthorName = author?.Name;
            state.Monitored = primary.IsMonitoredForMediaType(mediaType);
            state.AuthorMonitored = author != null && author.IsMonitoredForMediaType(mediaType == BookMediaType.Audiobook);
            state.HasFiles = withFiles.Contains(primary.Id) || held.Contains(primary);
            state.RuleBookId = listings.First().Id;
            state.AnyRowMonitored = listings.Concat(held).Any(b => b.IsMonitoredForMediaType(mediaType));

            return state;
        }

        // The rows that hold the file of a book under its other author, by the id of the row without
        // one. They are often not among the rows of the series: an author's refresh links that
        // author's books only.
        private Dictionary<int, Book> RowsHeldByOtherAuthors(IEnumerable<Book> rows, HashSet<int> withFiles)
        {
            var result = new Dictionary<int, Book>();
            if (_sharedCopies == null)
            {
                return result;
            }

            try
            {
                var owners = _sharedCopies.FindOwners(rows.Select(b => b.Id).Where(id => !withFiles.Contains(id)));
                if (!owners.Any())
                {
                    return result;
                }

                var books = (_bookService.GetBooks(owners.Values.Select(o => o.OwnerBookId).Distinct().ToList()) ?? new List<Book>()).ToDictionary(b => b.Id);
                foreach (var (bookId, owner) in owners)
                {
                    if (books.TryGetValue(owner.OwnerBookId, out var book))
                    {
                        result[bookId] = book;
                    }
                }
            }
            catch (Exception ex)
            {
                _logger.Debug(ex, "Talearr: unable to read which books have their file under another author");
            }

            return result;
        }

        private HashSet<int> BooksWithFiles(List<int> bookIds)
        {
            try
            {
                return (_mediaFileService.GetFilesByBooks(bookIds) ?? new List<BookFile>())
                    .Select(f => f.Edition?.BookId ?? 0)
                    .Where(id => id > 0)
                    .ToHashSet();
            }
            catch (Exception ex)
            {
                _logger.Debug(ex, "Talearr: unable to read the files of {0} books", bookIds.Count);
                return new HashSet<int>();
            }
        }

        // The book rows of one work in every format: the linked rows plus the author's rows with the
        // same BaseBookId (the other format's row is not always linked to a series row).
        private List<Book> RowsOfWork(string workKey, List<Book> linked, Dictionary<int, List<Book>> authorBooks)
        {
            var rows = new Dictionary<int, Book>();
            foreach (var book in linked)
            {
                rows[book.Id] = book;
            }

            if (workKey.StartsWith("id:", StringComparison.Ordinal))
            {
                return rows.Values.ToList();
            }

            foreach (var authorId in linked.Select(b => b.AuthorId).Where(id => id > 0).Distinct())
            {
                if (!authorBooks.TryGetValue(authorId, out var books))
                {
                    try
                    {
                        books = _bookService.GetBooksByAuthor(authorId) ?? new List<Book>();
                    }
                    catch (Exception ex)
                    {
                        _logger.Debug(ex, "Talearr: unable to read the books of author {0}", authorId);
                        books = new List<Book>();
                    }

                    authorBooks[authorId] = books;
                }

                foreach (var book in books.Where(b => string.Equals(b.BaseBookId?.Trim(), workKey, StringComparison.OrdinalIgnoreCase)))
                {
                    rows[book.Id] = book;
                }
            }

            return rows.Values.ToList();
        }

        private Author AuthorOf(int authorId, Dictionary<int, Author> cache)
        {
            if (authorId <= 0)
            {
                return null;
            }

            if (!cache.TryGetValue(authorId, out var author))
            {
                try
                {
                    author = _authorService.GetAuthor(authorId);
                }
                catch (Exception)
                {
                    author = null;
                }

                cache[authorId] = author;
            }

            return author;
        }

        private static string WorkKey(Book book)
        {
            return string.IsNullOrWhiteSpace(book.BaseBookId) ? "id:" + book.Id.ToString(CultureInfo.InvariantCulture) : book.BaseBookId.Trim();
        }

        // The series a row belongs to, with all its rows.
        private TalearrSeriesGroup GroupFor(int seriesId)
        {
            Series series;
            try
            {
                series = _seriesService.GetSeries(seriesId);
            }
            catch (Exception)
            {
                series = null;
            }

            if (series == null)
            {
                return null;
            }

            var groups = GroupRows(_seriesService.GetAllSeries());
            var keys = KeysOf(series);
            var group = groups.FirstOrDefault(g => g.Rows.Any(r => r.Id == series.Id)) ??
                        groups.FirstOrDefault(g => g.Keys.Intersect(keys, StringComparer.OrdinalIgnoreCase).Any());

            if (group == null)
            {
                return new TalearrSeriesGroup { Key = keys[0], Keys = keys, Rows = new List<Series> { series } };
            }

            if (!group.Rows.Any(r => r.Id == series.Id))
            {
                group.Rows = group.Rows.Append(series).OrderBy(r => r.MediaType).ThenBy(r => r.Id).ToList();
            }

            return group;
        }

        // The rule of a series, whichever of its ids it is stored under.
        private static TalearrSeriesRule RuleOf(TalearrSeriesGroup group, Func<string, TalearrSeriesRule> get)
        {
            var found = group.Keys.Select(get).Where(r => r != null).ToList();
            return found.Count > 1 ? MergeRules(found) : found.FirstOrDefault();
        }

        // The same, for a change (call under the lock): two rules become one stored rule.
        private TalearrSeriesRule StoredRuleOf(TalearrSeriesGroup group)
        {
            var found = group.Keys.Select(_store.Get).Where(r => r != null).ToList();
            if (found.Count <= 1)
            {
                return found.FirstOrDefault();
            }

            var merged = MergeRules(found);
            _store.Save(merged);
            foreach (var extra in found.Skip(1))
            {
                _store.Remove(extra.SeriesKey);
            }

            _logger.Info("Talearr: series '{0}' had {1} monitoring rules, now one.", merged.Title, found.Count);
            return merged;
        }

        private bool TouchesAuthor(List<Series> rows, int authorId)
        {
            var bookIds = rows.SelectMany(r => _linkService.GetLinksBySeries(r.Id) ?? new List<SeriesBookLink>()).Select(l => l.BookId).Distinct().ToList();
            return bookIds.Any() && (_bookService.GetBooks(bookIds) ?? new List<Book>()).Any(b => b.AuthorId == authorId);
        }

        private TalearrSeriesSummary Summarize(string key, List<Series> rows, List<TalearrSeriesEntry> entries, TalearrSeriesRule rule)
        {
            var main = rows.FirstOrDefault(r => r.MediaType == BookMediaType.Audiobook) ?? rows.First();
            return new TalearrSeriesSummary
            {
                SeriesId = main.Id,
                SeriesIds = rows.Select(r => r.Id).ToList(),
                SeriesKey = key,
                Title = TitleOf(rows),
                Authors = entries.Select(e => e.AuthorName).Where(n => !string.IsNullOrWhiteSpace(n)).Distinct(StringComparer.OrdinalIgnoreCase).ToList(),
                BookCount = entries.Count(e => e.SkipReason == null),

                // Of the books counted above, so the list never reads "4 / 3".
                AudiobookFiles = entries.Count(e => e.SkipReason == null && e.Audiobook?.HasFiles == true),
                EbookFiles = entries.Count(e => e.SkipReason == null && e.Ebook?.HasFiles == true),
                Rule = rule
            };
        }

        private static string TitleOf(List<Series> rows)
        {
            return rows.Select(r => r.Title).FirstOrDefault(t => !string.IsNullOrWhiteSpace(t));
        }

        private static string DescribeFormats(TalearrSeriesRule rule)
        {
            if (rule.Audiobook && rule.Ebook)
            {
                return "audiobooks and ebooks";
            }

            return rule.Audiobook ? "audiobooks" : "ebooks";
        }

        private static string Prefixed(string source, string id)
        {
            if (string.IsNullOrWhiteSpace(id))
            {
                return null;
            }

            var trimmed = id.Trim().ToLowerInvariant();
            return trimmed.Contains(':') ? trimmed : source + ":" + trimmed;
        }
    }
}
