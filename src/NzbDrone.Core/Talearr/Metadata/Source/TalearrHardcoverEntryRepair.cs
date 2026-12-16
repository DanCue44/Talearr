using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using NLog;
using NzbDrone.Core.Books;

namespace NzbDrone.Core.Talearr.Metadata.Source
{
    public interface ITalearrHardcoverEntryRepair
    {
        // The proper Hardcover id ("hc:N") for a library author whose Hardcover entry looks
        // wrong (a doubled name, or a name that does not match), or null when the entry is fine
        // or no clear proper entry exists. entryName is the current entry's name when the caller
        // already has it; null means "look it up only if the library name is doubled".
        string FindProperEntry(string libraryName, string currentHardcoverId, string entryName);

        // Points the author at the proper entry and moves the author's Audible setting and kept
        // audiobooks with it. The caller saves the author.
        void MoveAuthor(Author author, string properHardcoverId);

        // Kept audiobooks (and the Audible setting) requested under another Hardcover entry of
        // the same library author follow it to the author's own entry.
        void MoveAudibleSettings(string fromHardcoverId, string toHardcoverId);
    }

    // Talearr #29: the metadata server joins Hardcover's two entries for one author and could
    // hand the library author the broken one ("Nathan Hystad, Nathan Hystad", 1 book), and a
    // request for a book under that entry could attach it too. Refreshing from it renamed the
    // author and left the rest of the books behind. This finds the proper entry by name
    // (one Hardcover request for the entry, one for the name, both cached).
    public class TalearrHardcoverEntryRepair : ITalearrHardcoverEntryRepair
    {
        public static readonly TimeSpan CacheLifetime = TimeSpan.FromHours(12);

        private readonly ITalearrHardcoverMetadataClient _hardcover;
        private readonly ITalearrAudibleSourceSettings _audibleSettings;
        private readonly Logger _logger;
        private readonly Func<DateTime> _clock;
        private readonly ConcurrentDictionary<string, (DateTime At, string ProperId)> _answers =
            new ConcurrentDictionary<string, (DateTime At, string ProperId)>(StringComparer.OrdinalIgnoreCase);

        public TalearrHardcoverEntryRepair(ITalearrHardcoverMetadataClient hardcover, ITalearrAudibleSourceSettings audibleSettings, Logger logger)
            : this(hardcover, audibleSettings, logger, () => DateTime.UtcNow)
        {
        }

        internal TalearrHardcoverEntryRepair(ITalearrHardcoverMetadataClient hardcover, ITalearrAudibleSourceSettings audibleSettings, Logger logger, Func<DateTime> clock)
        {
            _hardcover = hardcover;
            _audibleSettings = audibleSettings;
            _logger = logger;
            _clock = clock;
        }

        public string FindProperEntry(string libraryName, string currentHardcoverId, string entryName)
        {
            if (string.IsNullOrWhiteSpace(libraryName) ||
                !TalearrSourcePayloads.TryParseId(currentHardcoverId, out var currentId) ||
                _hardcover?.IsConfigured != true)
            {
                return null;
            }

            // Cheap gate: without the entry's name, only a library name that is already doubled
            // is worth a lookup.
            if (entryName == null
                    ? !TalearrHardcoverAuthorEntry.IsDoubledName(libraryName)
                    : !TalearrHardcoverAuthorEntry.IsDoubtfulEntry(libraryName, entryName))
            {
                return null;
            }

            var expected = TalearrHardcoverAuthorEntry.SingleName(libraryName);
            var key = $"{currentId}|{expected}";
            var now = _clock();
            if (_answers.TryGetValue(key, out var cached) && now - cached.At < CacheLifetime)
            {
                return cached.ProperId;
            }

            try
            {
                var current = _hardcover.GetAuthorSignatures(new[] { currentId })?.Values.FirstOrDefault()
                              ?? new HardcoverAuthorSignature { AuthorId = currentId, Name = entryName };
                if (!TalearrHardcoverAuthorEntry.IsDoubtfulEntry(libraryName, current.Name ?? entryName ?? string.Empty))
                {
                    _answers[key] = (now, null);
                    return null;
                }

                var candidates = _hardcover.FindAuthorsByName(expected) ?? new List<HardcoverAuthorSignature>();
                var proper = TalearrHardcoverAuthorEntry.PickProperEntry(expected, current, candidates);
                var properId = proper == null ? null : $"hc:{proper.AuthorId}";

                if (proper != null)
                {
                    _logger.Info("Talearr: Hardcover entry hc:{0} ('{1}', {2} books) is not the proper entry for author '{3}'; the proper entry is {4} ('{5}', {6} books)",
                        currentId, current.Name, current.BooksCount, libraryName, properId, proper.Name, proper.BooksCount);
                }
                else
                {
                    _logger.Debug("Talearr: Hardcover entry hc:{0} ('{1}') looks doubtful for author '{2}', but no clear proper entry was found ({3} candidates)",
                        currentId, current.Name, libraryName, candidates.Count);
                }

                _answers[key] = (now, properId);
                return properId;
            }
            catch (Exception ex)
            {
                _logger.Debug(ex, "Talearr: unable to check the Hardcover entry of author '{0}'", libraryName);
                return null;
            }
        }

        public void MoveAuthor(Author author, string properHardcoverId)
        {
            if (author == null || !TalearrSourcePayloads.TryParseId(properHardcoverId, out _))
            {
                return;
            }

            var from = author.HardcoverAuthorId;
            author.HardcoverAuthorId = properHardcoverId.Trim();
            MoveAudibleSettings(from, author.HardcoverAuthorId);
            _logger.Info("Talearr: author '{0}' now refreshes from Hardcover entry {1} instead of {2}", author.Name, author.HardcoverAuthorId, from);
        }

        public void MoveAudibleSettings(string fromHardcoverId, string toHardcoverId)
        {
            if (string.IsNullOrWhiteSpace(fromHardcoverId) || string.IsNullOrWhiteSpace(toHardcoverId) ||
                string.Equals(fromHardcoverId.Trim(), toHardcoverId.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            try
            {
                _audibleSettings?.MoveAuthor(fromHardcoverId, toHardcoverId);
            }
            catch (Exception ex)
            {
                _logger.Warn(ex, "Talearr: unable to move the Audible settings of {0} to {1}", fromHardcoverId, toHardcoverId);
            }
        }
    }
}
