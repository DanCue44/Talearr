using System;
using System.Collections.Generic;
using System.Data;
using System.Linq;
using Dapper;
using NLog;
using NzbDrone.Core.Books;
using NzbDrone.Core.Books.Events;
using NzbDrone.Core.Messaging.Events;
using NzbDrone.Core.Talearr.Recordings;

namespace NzbDrone.Core.Talearr.Covers
{
    public interface ITalearrCoverChoiceService
    {
        // The cover the user picked for a book row, or null when the book follows its edition.
        string GetUrl(int bookId);

        bool Set(int bookId, string url);
        bool Clear(int bookId);

        // True when the cover next to the book's files must follow the user even if it gets smaller:
        // a cover is picked, or the pick was removed since Talearr started.
        bool OverridesSidecar(int bookId);
    }

    // Talearr: the covers users picked, in the CoverChoices table of talearr.db. Covers are mapped
    // for every book in a list, so the table is read once and kept in memory. Best effort like the
    // other talearr.db stores: a failure reads as "nothing picked".
    public class TalearrCoverChoiceService : ITalearrCoverChoiceService, IHandle<BookDeletedEvent>
    {
        private readonly ITalearrDatabase _database;
        private readonly Logger _logger;
        private readonly object _lock = new object();
        private readonly HashSet<int> _cleared = new HashSet<int>();

        private Dictionary<int, string> _choices;

        public TalearrCoverChoiceService(ITalearrDatabase database, Logger logger)
        {
            _database = database;
            _logger = logger;
        }

        public string GetUrl(int bookId)
        {
            lock (_lock)
            {
                return Choices().TryGetValue(bookId, out var url) ? url : null;
            }
        }

        public bool OverridesSidecar(int bookId)
        {
            lock (_lock)
            {
                return Choices().ContainsKey(bookId) || _cleared.Contains(bookId);
            }
        }

        public bool Set(int bookId, string url)
        {
            if (bookId <= 0 || string.IsNullOrWhiteSpace(url))
            {
                return false;
            }

            lock (_lock)
            {
                var saved = Run("save a cover choice", false, connection => connection.Execute(@"
INSERT INTO CoverChoices (BookId, Url, UpdatedAt)
VALUES (@BookId, @Url, @UpdatedAt)
ON CONFLICT (BookId) DO UPDATE SET Url = excluded.Url, UpdatedAt = excluded.UpdatedAt;", new
                {
                    BookId = bookId,
                    Url = url.Trim(),
                    UpdatedAt = TalearrRecordingsStore.FormatDate(DateTime.UtcNow)
                }) > 0);

                _choices = null;
                return saved;
            }
        }

        public bool Clear(int bookId)
        {
            lock (_lock)
            {
                if (!Remove(new[] { bookId }))
                {
                    return false;
                }

                _cleared.Add(bookId);
                return true;
            }
        }

        public void Handle(BookDeletedEvent message)
        {
            var ids = (message?.DeletedBooks ?? new List<Book>())
                .Append(message?.Book)
                .Where(b => b != null && b.Id > 0)
                .Select(b => b.Id)
                .Distinct()
                .ToList();

            lock (_lock)
            {
                Remove(ids.Where(Choices().ContainsKey).ToList());
                _cleared.ExceptWith(ids);
            }
        }

        private bool Remove(IReadOnlyCollection<int> bookIds)
        {
            if (bookIds.Count == 0)
            {
                return true;
            }

            var removed = Run("remove a cover choice", false, connection =>
            {
                // Ids are inlined: Chaptarr's Dapper handlers turn an int list parameter into JSON.
                connection.Execute($"DELETE FROM CoverChoices WHERE BookId IN ({string.Join(", ", bookIds)})");
                return true;
            });

            _choices = null;
            return removed;
        }

        private Dictionary<int, string> Choices()
        {
            return _choices ??= Run("read cover choices", new Dictionary<int, string>(), connection =>
                connection.Query<Row>("SELECT BookId, Url FROM CoverChoices").ToDictionary(r => (int)r.BookId, r => r.Url));
        }

        private T Run<T>(string what, T fallback, Func<IDbConnection, T> action)
        {
            try
            {
                using var connection = _database.OpenConnection();
                return action(connection);
            }
            catch (Exception ex) when (_database.IsCorruption(ex))
            {
                _database.Reset($"corruption found during {what}");
                return fallback;
            }
            catch (Exception ex)
            {
                _logger.Warn(ex, "Talearr: could not {0} in {1}", what, TalearrDatabase.FileName);
                return fallback;
            }
        }

        private sealed class Row
        {
            public long BookId { get; set; }
            public string Url { get; set; }
        }
    }
}
