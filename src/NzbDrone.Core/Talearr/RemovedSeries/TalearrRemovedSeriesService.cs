using System;
using System.Collections.Generic;
using System.Linq;
using NLog;
using NzbDrone.Core.Books;
using NzbDrone.Core.Talearr.BookEdits;
using NzbDrone.Core.Talearr.Metadata.Source;

namespace NzbDrone.Core.Talearr.RemovedSeries
{
    public interface ITalearrRemovedSeriesService
    {
        // Removes the series (both formats and any narrator copies) from the author's books and
        // keeps it out of later refreshes.
        TalearrRemoveSeriesResult Remove(int seriesId, int authorId);

        List<TalearrRemovedSeriesEntry> GetForAuthor(int authorId);

        // The series comes back on the author's next refresh.
        bool Restore(int id);

        // Refresh hooks. No-ops when nothing is removed; they never throw.
        List<Series> FilterRemote(List<Series> remote);
        bool IsRemoved(string title);
        void ReapplyAuthor(int authorId);
    }

    // Talearr #14: Remove series on an author page. The metadata keeps listing the series, so the
    // removal is kept in talearr.db by the series' provider ids and every refresh leaves it out.
    // A series made from the books' own details has no provider id and is changed in Edit book
    // details instead.
    public class TalearrRemovedSeriesService : ITalearrRemovedSeriesService
    {
        private static readonly TimeSpan CacheLifetime = TimeSpan.FromMinutes(5);

        private readonly ITalearrRemovedSeriesStore _store;
        private readonly ITalearrBookEditLibrary _library;
        private readonly Logger _logger;
        private readonly object _lock = new object();

        private List<TalearrRemovedSeriesEntry> _cache;
        private DateTime _cachedAt;

        public TalearrRemovedSeriesService(ITalearrRemovedSeriesStore store, ITalearrBookEditLibrary library, Logger logger)
        {
            _store = store;
            _library = library;
            _logger = logger;
        }

        public TalearrRemoveSeriesResult Remove(int seriesId, int authorId)
        {
            var series = _library.GetSeries(seriesId);
            if (series == null)
            {
                return new TalearrRemoveSeriesResult { Status = TalearrRemoveSeriesStatus.NotFound, Message = $"Series {seriesId} not found" };
            }

            if (series.IsNarratorVariant)
            {
                return new TalearrRemoveSeriesResult
                {
                    Status = TalearrRemoveSeriesStatus.NarratorCopy,
                    Message = "This is a narrator copy of a series. Remove the series itself instead."
                };
            }

            var ids = ProviderIds(series);
            if (ids.Count == 0)
            {
                return new TalearrRemoveSeriesResult
                {
                    Status = TalearrRemoveSeriesStatus.NotFromMetadata,
                    Message = "This series does not come from the metadata. Change the books' series in Edit book details instead."
                };
            }

            if (authorId <= 0)
            {
                authorId = _library.GetLinksBySeries(seriesId)
                    .Select(l => _library.GetBook(l.BookId)?.AuthorId ?? 0)
                    .FirstOrDefault(id => id > 0);
            }

            // Every row of the series: the other format's row and narrator copies share its ids.
            var targets = _library.GetAuthorSeries(authorId)
                .Where(s => s != null && s.Id != series.Id &&
                            (ProviderIds(s).Intersect(ids, StringComparer.OrdinalIgnoreCase).Any() ||
                             (s.IsNarratorVariant && ids.Contains(s.BaseSeriesId ?? string.Empty, StringComparer.OrdinalIgnoreCase))))
                .Prepend(series)
                .GroupBy(s => s.Id)
                .Select(g => g.First())
                .ToList();

            foreach (var target in targets)
            {
                ids = ids.Union(ProviderIds(target), StringComparer.OrdinalIgnoreCase).ToList();
            }

            var title = series.Title;
            var entry = _store.Add(new TalearrRemovedSeriesEntry { AuthorId = authorId, Title = title, ProviderIds = ids });
            if (entry == null)
            {
                return new TalearrRemoveSeriesResult { Status = TalearrRemoveSeriesStatus.NotSaved, Message = "Could not save the removal; nothing was changed" };
            }

            Invalidate();

            var bookIds = new HashSet<int>();
            foreach (var target in targets)
            {
                var links = _library.GetLinksBySeries(target.Id);
                bookIds.UnionWith(links.Select(l => l.BookId));
                _library.DeleteLinks(links);
                _library.DeleteSeries(target.Id);
            }

            var removedIds = targets.Select(t => t.Id).ToHashSet();
            FixMainSeries(bookIds.Select(_library.GetBook).Where(b => b != null), removedIds, new[] { entry });

            _logger.Info("Talearr: removed series '{0}' ({1}) from {2} books", title, string.Join(", ", ids), bookIds.Count);

            return new TalearrRemoveSeriesResult { Status = TalearrRemoveSeriesStatus.Removed, Entry = entry, BooksUnlinked = bookIds.Count };
        }

        public List<TalearrRemovedSeriesEntry> GetForAuthor(int authorId)
        {
            return Snapshot().Where(e => e.AuthorId == authorId).ToList();
        }

        public bool Restore(int id)
        {
            var restored = _store.Remove(id);
            Invalidate();
            return restored;
        }

        public List<Series> FilterRemote(List<Series> remote)
        {
            try
            {
                var removed = RemovedIds();
                if (removed.Count == 0 || remote == null)
                {
                    return remote;
                }

                var kept = remote.Where(s => s == null || !ProviderIds(s).Any(removed.Contains)).ToList();
                if (kept.Count != remote.Count)
                {
                    _logger.Debug("Talearr: left out {0} removed series", remote.Count - kept.Count);
                }

                return kept;
            }
            catch (Exception ex)
            {
                _logger.Warn(ex, "Talearr: could not apply removed series");
                return remote;
            }
        }

        public bool IsRemoved(string title)
        {
            var key = TalearrSourceGapFill.Normalize(title);
            return key.Length > 0 && Snapshot().Any(e => TalearrSourceGapFill.Normalize(e.Title) == key);
        }

        public void ReapplyAuthor(int authorId)
        {
            try
            {
                var entries = Snapshot();
                if (entries.Count == 0)
                {
                    return;
                }

                FixMainSeries(_library.GetBooksByAuthor(authorId), new HashSet<int>(), entries);
            }
            catch (Exception ex)
            {
                _logger.Warn(ex, "Talearr: could not apply removed series to author {0}", authorId);
            }
        }

        // A book whose main series (Books.SeriesId/SeriesName, used by naming and the book page) is
        // a removed one takes its next series instead. A book in no other series keeps the name.
        private void FixMainSeries(IEnumerable<Book> rows, HashSet<int> removedSeriesIds, IEnumerable<TalearrRemovedSeriesEntry> entries)
        {
            var removedTitles = entries.Select(e => TalearrSourceGapFill.Normalize(e.Title)).Where(t => t.Length > 0).ToHashSet();
            var changed = new List<Book>();

            foreach (var row in rows.Where(r => r != null && r.Id > 0))
            {
                var onRemoved = (row.SeriesId.HasValue && removedSeriesIds.Contains(row.SeriesId.Value)) ||
                                removedTitles.Contains(TalearrSourceGapFill.Normalize(row.SeriesName));
                if (!onRemoved)
                {
                    continue;
                }

                var next = _library.GetLinks(row.Id)
                    .Where(l => !string.Equals(l.SeriesInstanceType, "narrator_variant", StringComparison.OrdinalIgnoreCase) && !removedSeriesIds.Contains(l.SeriesId))
                    .Select(l => new { Link = l, Series = _library.GetSeries(l.SeriesId) })
                    .Where(x => x.Series != null && x.Series.IsOriginal && !removedTitles.Contains(TalearrSourceGapFill.Normalize(x.Series.Title)))
                    .OrderByDescending(x => x.Link.IsPrimary)
                    .ThenBy(x => x.Link.SeriesPosition > 0 ? x.Link.SeriesPosition : int.MaxValue)
                    .FirstOrDefault();

                if (next == null)
                {
                    continue;
                }

                var position = string.IsNullOrWhiteSpace(next.Link.Position) ? null : next.Link.Position;
                if (row.SeriesId == next.Series.Id && row.SeriesName == next.Series.Title && row.SeriesPosition == position)
                {
                    continue;
                }

                row.SeriesId = next.Series.Id;
                row.SeriesName = next.Series.Title;
                row.SeriesPosition = position;
                changed.Add(row);
            }

            _library.SaveBooks(changed);
        }

        internal static List<string> ProviderIds(Series series)
        {
            return new[] { series?.GoodreadsSeriesId, series?.HardcoverSeriesId, series?.AmazonSeriesAsin, series?.OpenLibrarySeriesId }
                .Where(id => !string.IsNullOrWhiteSpace(id))
                .Select(id => id.Trim())
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        private HashSet<string> RemovedIds()
        {
            return Snapshot().SelectMany(e => e.ProviderIds).ToHashSet(StringComparer.OrdinalIgnoreCase);
        }

        private List<TalearrRemovedSeriesEntry> Snapshot()
        {
            lock (_lock)
            {
                if (_cache == null || DateTime.UtcNow - _cachedAt > CacheLifetime)
                {
                    _cache = _store.GetAll();
                    _cachedAt = DateTime.UtcNow;
                }

                return _cache.ToList();
            }
        }

        private void Invalidate()
        {
            lock (_lock)
            {
                _cache = null;
            }
        }
    }
}
