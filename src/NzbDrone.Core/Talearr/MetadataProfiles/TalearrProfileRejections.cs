using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using NzbDrone.Core.Books;
using NzbDrone.Core.Books.Services;
using NzbDrone.Core.MetadataSource;

namespace NzbDrone.Core.Talearr.MetadataProfiles
{
    // Talearr (#30): a requested book passes the book rules of its metadata profile, but its
    // editions still meet the language and identifier rules. When those leave none, the book
    // is never added. Remembering why lets Add Book and a waiting request say so, instead of
    // treating the book as one the metadata server has not finished yet.
    public static class TalearrProfileRejections
    {
        private static readonly TimeSpan KeepFor = TimeSpan.FromHours(12);
        private static readonly ConcurrentDictionary<string, Entry> Entries = new ConcurrentDictionary<string, Entry>(StringComparer.OrdinalIgnoreCase);

        public static Func<DateTime> Now { get; set; } = () => DateTime.UtcNow;

        public static void Record(Book book, string reason)
        {
            if (book == null || string.IsNullOrWhiteSpace(reason))
            {
                return;
            }

            var entry = new Entry(reason, Now());
            foreach (var key in Keys(book))
            {
                Entries[key] = entry;
            }
        }

        public static void Clear(Book book)
        {
            if (book == null)
            {
                return;
            }

            foreach (var key in Keys(book))
            {
                Entries.TryRemove(key, out _);
            }
        }

        public static string Find(string workProviderId, BookMediaType mediaType)
        {
            var key = Key(workProviderId, mediaType);
            if (key == null || !Entries.TryGetValue(key, out var entry))
            {
                return null;
            }

            if (Now() - entry.At > KeepFor)
            {
                Entries.TryRemove(key, out _);
                return null;
            }

            return entry.Reason;
        }

        public static void Reset()
        {
            Entries.Clear();
        }

        public static string Describe(Book book, string profileName, IReadOnlyCollection<Edition> editions, Func<Edition, bool> languageAllowed, IReadOnlyCollection<string> allowedLanguages, bool allowUnknownLanguage, Func<Edition, bool> identifiersMet)
        {
            var kind = book?.MediaType == BookMediaType.Audiobook ? "audiobook" : "ebook";
            var title = string.IsNullOrWhiteSpace(book?.Title) ? "this book" : $"'{book.Title}'";
            var count = editions?.Count ?? 0;
            var what = count == 1 ? "its only edition" : $"all {count} of its editions";

            var reasons = new List<string>();
            var wrongLanguage = (editions ?? Array.Empty<Edition>()).Where(e => !languageAllowed(e)).ToList();
            if (wrongLanguage.Any())
            {
                var listed = wrongLanguage
                    .Select(e => string.IsNullOrWhiteSpace(e.Language) ? null : LanguageName(e.Language))
                    .ToList();
                var named = listed.Where(l => l != null).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                var missing = listed.Any(l => l == null);

                var parts = new List<string>();
                if (named.Any())
                {
                    parts.Add($"listed as {string.Join(", ", named)}");
                }

                if (missing)
                {
                    parts.Add(allowUnknownLanguage ? "no language listed and a title that does not look English" : "no language listed, and the profile does not allow unknown languages");
                }

                var allowed = allowedLanguages != null && allowedLanguages.Any()
                    ? string.Join(", ", allowedLanguages.Select(LanguageName))
                    : "none";
                reasons.Add($"edition language not allowed ({string.Join("; ", parts)}; the profile allows {allowed})");
            }

            if ((editions ?? Array.Empty<Edition>()).Any(e => languageAllowed(e) && !identifiersMet(e)))
            {
                reasons.Add("missing the identifiers the profile requires");
            }

            if (!reasons.Any())
            {
                reasons.Add("filtered out by the profile's edition rules");
            }

            return $"The {kind} metadata profile '{profileName}' turned down {what} of {title}: {string.Join("; ", reasons)}. Change the profile, then add the book again.";
        }

        private static string LanguageName(string code)
        {
            var trimmed = EditionMetadataProfileFilter.NormalizeLanguageBucket(code) ?? code?.Trim();
            if (string.IsNullOrEmpty(trimmed))
            {
                return trimmed;
            }

            var culture = CultureInfo.GetCultures(CultureTypes.NeutralCultures)
                .FirstOrDefault(c => string.Equals(c.ThreeLetterISOLanguageName, trimmed, StringComparison.OrdinalIgnoreCase) ||
                                     string.Equals(c.TwoLetterISOLanguageName, trimmed, StringComparison.OrdinalIgnoreCase) ||
                                     string.Equals(c.EnglishName, trimmed, StringComparison.OrdinalIgnoreCase));
            return culture?.EnglishName ?? trimmed;
        }

        private static IEnumerable<string> Keys(Book book)
        {
            return BookEditionIdentity.GetCanonicalWorkProviderIds(book).Select(id => Key(id, book.MediaType)).Where(k => k != null).Distinct();
        }

        private static string Key(string providerId, BookMediaType mediaType)
        {
            if (string.IsNullOrWhiteSpace(providerId))
            {
                return null;
            }

            var id = ProviderIdHelper.TryNormalize(providerId.Trim(), null, out var normalized) ? normalized : providerId.Trim();
            return $"{id}::{mediaType}";
        }

        private sealed class Entry
        {
            public Entry(string reason, DateTime at)
            {
                Reason = reason;
                At = at;
            }

            public string Reason { get; }
            public DateTime At { get; }
        }
    }
}
