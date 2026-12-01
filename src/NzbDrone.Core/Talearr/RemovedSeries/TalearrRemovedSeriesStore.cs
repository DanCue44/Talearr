using System;
using System.Collections.Generic;
using System.Data;
using System.Linq;
using Dapper;
using NLog;
using NzbDrone.Core.Talearr.Recordings;

namespace NzbDrone.Core.Talearr.RemovedSeries
{
    public interface ITalearrRemovedSeriesStore
    {
        // Every removed series. Empty when talearr.db is unusable.
        List<TalearrRemovedSeriesEntry> GetAll();

        // Null when the write did not reach talearr.db.
        TalearrRemovedSeriesEntry Add(TalearrRemovedSeriesEntry entry);
        bool Remove(int id);
    }

    // Talearr: the RemovedSeries table in talearr.db. Best effort like the other talearr.db
    // stores: a failure is logged and reads as "nothing removed".
    public class TalearrRemovedSeriesStore : ITalearrRemovedSeriesStore
    {
        private readonly ITalearrDatabase _database;
        private readonly Logger _logger;

        public TalearrRemovedSeriesStore(ITalearrDatabase database, Logger logger)
        {
            _database = database;
            _logger = logger;
        }

        public List<TalearrRemovedSeriesEntry> GetAll()
        {
            return Run("read removed series", new List<TalearrRemovedSeriesEntry>(), connection =>
                connection.Query<Row>("SELECT * FROM RemovedSeries ORDER BY Id")
                    .Select(ToModel)
                    .Where(e => e != null)
                    .ToList());
        }

        public TalearrRemovedSeriesEntry Add(TalearrRemovedSeriesEntry entry)
        {
            if (entry == null || string.IsNullOrWhiteSpace(entry.Title) || entry.ProviderIds == null || entry.ProviderIds.Count == 0)
            {
                return null;
            }

            var removedAt = entry.RemovedAt == default ? DateTime.UtcNow : entry.RemovedAt;
            return Run("store a removed series", null, connection =>
            {
                var id = connection.ExecuteScalar<long>(@"
INSERT INTO RemovedSeries (AuthorId, Title, ProviderIds, RemovedAt)
VALUES (@AuthorId, @Title, @ProviderIds, @RemovedAt);
SELECT last_insert_rowid();", new
                {
                    entry.AuthorId,
                    Title = entry.Title.Trim(),
                    ProviderIds = string.Join(" ", entry.ProviderIds),
                    RemovedAt = TalearrRecordingsStore.FormatDate(removedAt)
                });

                return new TalearrRemovedSeriesEntry
                {
                    Id = (int)id,
                    AuthorId = entry.AuthorId,
                    Title = entry.Title.Trim(),
                    ProviderIds = entry.ProviderIds.ToList(),
                    RemovedAt = removedAt
                };
            });
        }

        public bool Remove(int id)
        {
            return Run("restore a removed series", false, connection =>
                connection.Execute("DELETE FROM RemovedSeries WHERE Id = @Id", new { Id = id }) > 0);
        }

        private static TalearrRemovedSeriesEntry ToModel(Row row)
        {
            if (row == null || string.IsNullOrWhiteSpace(row.Title) || string.IsNullOrWhiteSpace(row.ProviderIds))
            {
                return null;
            }

            return new TalearrRemovedSeriesEntry
            {
                Id = (int)row.Id,
                AuthorId = (int)row.AuthorId,
                Title = row.Title,
                ProviderIds = row.ProviderIds.Split(' ', StringSplitOptions.RemoveEmptyEntries).ToList(),
                RemovedAt = TalearrRecordingsStore.ParseDate(row.RemovedAt)
            };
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
            public long Id { get; set; }
            public long AuthorId { get; set; }
            public string Title { get; set; }
            public string ProviderIds { get; set; }
            public string RemovedAt { get; set; }
        }
    }
}
