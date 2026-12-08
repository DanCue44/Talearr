using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using NzbDrone.Core.Books;
using NzbDrone.Core.Parser.Model;

namespace NzbDrone.Core.Talearr.Import
{
    // Talearr: import sometimes matches a download to another book by the same author (book 1 of
    // the series, the book named after the series, an omnibus) although the files plainly are the
    // grabbed book. This reads the download's own evidence and says whether it points to the
    // grabbed book: an ASIN, the series number next to the series or book title, the running time,
    // or the title tag. Evidence for the other book always wins, so a real wrong download is still
    // rejected.
    public static class TalearrGrabbedBookEvidence
    {
        private static readonly Regex AsinRegex = new Regex(@"\b(B0[0-9A-Z]{8})\b", RegexOptions.Compiled);
        private static readonly Regex NumberRegex = new Regex(@"(?<![\d.])(\d{1,3}(?:\.\d)?)(?![\d.])", RegexOptions.Compiled);

        private static readonly string[] TitleTagKeys = { "album", "title", "dc:title" };

        private static readonly string[] NumberWords =
        {
            "zero", "one", "two", "three", "four", "five", "six", "seven", "eight", "nine", "ten",
            "eleven", "twelve", "thirteen", "fourteen", "fifteen", "sixteen", "seventeen", "eighteen", "nineteen", "twenty"
        };

        // Within this many seconds, or 1.5 percent of the length, a running time is the same recording
        private const int DurationSlackSeconds = 180;

        public static string PointsToGrabbedBook(Book grabbed, Book matched, IReadOnlyCollection<LocalBook> files, string releaseTitle)
        {
            if (grabbed == null || matched == null || files == null || files.Count == 0)
            {
                return null;
            }

            var tagTitles = files.SelectMany(TitleTagValues).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            var texts = new List<string>(tagTitles);
            if (!string.IsNullOrWhiteSpace(releaseTitle))
            {
                texts.Add(releaseTitle);
            }

            texts.AddRange(files.SelectMany(FolderAndFileNames).Distinct(StringComparer.OrdinalIgnoreCase));

            // An ASIN in the tags, file names or release title is the strongest evidence there is.
            var asins = new HashSet<string>(
                files.SelectMany(AllTagValues).Concat(texts).SelectMany(text => AsinRegex.Matches(text ?? string.Empty).Select(m => m.Groups[1].Value)),
                StringComparer.OrdinalIgnoreCase);
            var grabbedAsins = BookAsins(grabbed);
            var matchedAsins = BookAsins(matched);
            var asinForGrabbed = asins.Overlaps(grabbedAsins.Except(matchedAsins, StringComparer.OrdinalIgnoreCase));
            var asinForMatched = asins.Overlaps(matchedAsins.Except(grabbedAsins, StringComparer.OrdinalIgnoreCase));

            if (asinForMatched)
            {
                return null;
            }

            var duration = TotalDurationSeconds(files);
            var durationForGrabbed = duration > 0 && DurationsAgree(duration, BookDurations(grabbed));
            var durationForMatched = duration > 0 && DurationsAgree(duration, BookDurations(matched));

            if (durationForMatched && !durationForGrabbed)
            {
                return null;
            }

            var titleForGrabbed = TitleNamesBook(tagTitles, grabbed, matched);
            if (TitleNamesBook(tagTitles, matched, grabbed))
            {
                return null;
            }

            var numberForGrabbed = NumberNamesBook(texts, grabbed, matched);
            if (NumberNamesBook(texts, matched, grabbed))
            {
                return null;
            }

            if (asinForGrabbed)
            {
                return "its ASIN";
            }

            if (numberForGrabbed)
            {
                return "its series number";
            }

            if (titleForGrabbed)
            {
                return "its title tag";
            }

            if (durationForGrabbed && !durationForMatched)
            {
                return "its running time";
            }

            return null;
        }

        // Does the release name a wanted book by title and, when the book has a series number, by
        // that number? Used to keep such a release out of the blocklist.
        public static bool ReleaseNamesBook(string releaseTitle, Book book)
        {
            if (string.IsNullOrWhiteSpace(releaseTitle) || book == null || string.IsNullOrWhiteSpace(book.Title))
            {
                return false;
            }

            var release = Normalize(releaseTitle);
            var title = Normalize(MainTitle(book.Title));
            if (title.Length == 0 || !ContainsPhrase(release, title))
            {
                return false;
            }

            var position = SeriesNumber(book);
            if (position == null)
            {
                return true;
            }

            var numbers = ReleaseNumbers(releaseTitle);
            return numbers.Count == 0 ? TitleCarriesNumber(book.Title, position.Value) : numbers.Contains(position.Value);
        }

        // The series numbers a release title names: "Rogue Ascension 8", "Book 8", "#8", "02".
        public static List<decimal> ReleaseNumbers(string releaseTitle)
        {
            var numbers = new List<decimal>();
            if (string.IsNullOrWhiteSpace(releaseTitle))
            {
                return numbers;
            }

            var cleaned = Regex.Replace(releaseTitle, @"\b(19|20)\d{2}\b", " ");
            cleaned = Regex.Replace(cleaned, @"\b\d{2,4}\s*(kbps|k|khz|mb|gb|p)\b", " ", RegexOptions.IgnoreCase);
            cleaned = AsinRegex.Replace(cleaned, " ");

            foreach (Match match in NumberRegex.Matches(cleaned))
            {
                if (decimal.TryParse(match.Groups[1].Value, NumberStyles.Number, CultureInfo.InvariantCulture, out var value) && value > 0)
                {
                    numbers.Add(value);
                }
            }

            foreach (Match match in Regex.Matches(cleaned.ToLowerInvariant(), @"\bbook\s+([a-z]+)\b"))
            {
                var index = Array.IndexOf(NumberWords, match.Groups[1].Value);
                if (index > 0)
                {
                    numbers.Add(index);
                }
            }

            return numbers.Distinct().ToList();
        }

        public static decimal? SeriesNumber(Book book)
        {
            if (book == null || book.IsOmnibus || string.IsNullOrWhiteSpace(book.SeriesPosition))
            {
                return null;
            }

            var match = Regex.Match(book.SeriesPosition, @"^\s*(\d{1,3}(?:\.\d+)?)\s*$");
            return match.Success && decimal.TryParse(match.Groups[1].Value, NumberStyles.Number, CultureInfo.InvariantCulture, out var value)
                ? value
                : null;
        }

        private static bool TitleNamesBook(List<string> tagTitles, Book book, Book other)
        {
            var title = Normalize(MainTitle(book.Title));
            var otherTitle = Normalize(MainTitle(other.Title));
            if (title.Length == 0 || title == otherTitle)
            {
                return false;
            }

            foreach (var tag in tagTitles)
            {
                var main = Normalize(MainTitle(tag));
                var full = Normalize(tag);

                // "The Golden Goblin: A Spellmonger Novel" names The Golden Goblin, not Spellmonger.
                if (main == title || full == Normalize(book.Title))
                {
                    return true;
                }

                // "Sanctuary 2.0: Underworld, Book 7" names Sanctuary 2.0 over Sanctuary: the longer
                // title is the more specific one, as long as the tag starts with it.
                if (title.Length > otherTitle.Length && title.Contains(otherTitle, StringComparison.Ordinal) && main.StartsWith(title, StringComparison.Ordinal))
                {
                    return true;
                }
            }

            return false;
        }

        private static bool NumberNamesBook(List<string> texts, Book book, Book other)
        {
            var position = SeriesNumber(book);
            if (position == null)
            {
                return false;
            }

            var otherPosition = SeriesNumber(other);
            if (otherPosition == position)
            {
                return false;
            }

            var names = new[] { book.SeriesName, MainTitle(StripPosition(book.Title)), MainTitle(StripPosition(other.Title)), other.SeriesName }
                .Where(name => !string.IsNullOrWhiteSpace(name))
                .Select(Normalize)
                .Where(name => name.Length >= 3)
                .Distinct()
                .ToList();

            foreach (var text in texts.Where(text => !string.IsNullOrWhiteSpace(text)))
            {
                var normalized = Normalize(text);
                foreach (var name in names)
                {
                    var index = normalized.IndexOf(name, StringComparison.Ordinal);
                    if (index < 0)
                    {
                        continue;
                    }

                    // "rogue ascension 8", "hell difficulty tutorial book 7", "callan 01"
                    var rest = normalized.Substring(index + name.Length);
                    var number = Regex.Match(rest, @"^\s+(?:(?:book|bk|vol|volume|part)\s+)?0*(\d{1,3}(?:\s\d)?)\b");
                    if (number.Success &&
                        decimal.TryParse(number.Groups[1].Value.Replace(' ', '.'), NumberStyles.Number, CultureInfo.InvariantCulture, out var value))
                    {
                        if (value == position)
                        {
                            return true;
                        }
                    }
                }

                // "Book 8" or "#8" with no name in front, in a text that names one of the two books
                if (names.Any(name => normalized.Contains(name, StringComparison.Ordinal)) &&
                    Regex.IsMatch(normalized, $@"\b(?:book|bk|vol|volume)\s+0*{Regex.Escape(position.Value.ToString(CultureInfo.InvariantCulture).Replace('.', ' '))}\b"))
                {
                    return true;
                }
            }

            return false;
        }

        private static bool TitleCarriesNumber(string title, decimal position)
        {
            return ReleaseNumbers(title).Contains(position);
        }

        private static string StripPosition(string title)
        {
            return Regex.Replace(title ?? string.Empty, @"\s*[\(\[][^\)\]]*(?:book|#|vol)[^\)\]]*[\)\]]\s*$", string.Empty, RegexOptions.IgnoreCase);
        }

        private static string MainTitle(string title)
        {
            if (string.IsNullOrWhiteSpace(title))
            {
                return string.Empty;
            }

            var colon = title.IndexOf(':');
            return (colon > 0 ? title.Substring(0, colon) : title).Trim();
        }

        private static bool ContainsPhrase(string haystack, string phrase)
        {
            return $" {haystack} ".Contains($" {phrase} ", StringComparison.Ordinal);
        }

        private static string Normalize(string value)
        {
            var builder = new StringBuilder();
            foreach (var ch in (value ?? string.Empty).Normalize(NormalizationForm.FormKD))
            {
                if (char.IsLetterOrDigit(ch))
                {
                    builder.Append(char.ToLowerInvariant(ch));
                }
                else if (ch == '\'' || ch == '’' || CharUnicodeInfo.GetUnicodeCategory(ch) == UnicodeCategory.NonSpacingMark)
                {
                    continue;
                }
                else if (builder.Length > 0 && builder[builder.Length - 1] != ' ')
                {
                    builder.Append(' ');
                }
            }

            var result = builder.ToString().Trim();
            return result.StartsWith("the ", StringComparison.Ordinal) ? result.Substring(4) : result;
        }

        private static HashSet<string> BookAsins(Book book)
        {
            var asins = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            void Add(string value)
            {
                if (!string.IsNullOrWhiteSpace(value))
                {
                    asins.Add(value.Trim());
                }
            }

            Add(book.ASIN);
            Add(book.AudibleASIN);
            foreach (var edition in SafeEditions(book))
            {
                Add(edition?.Asin);
                Add(edition?.AudibleASIN);
                foreach (var asin in edition?.Asins ?? new List<string>())
                {
                    Add(asin);
                }
            }

            return asins;
        }

        private static List<Edition> SafeEditions(Book book)
        {
            try
            {
                return book?.Editions ?? new List<Edition>();
            }
            catch (Exception)
            {
                return new List<Edition>();
            }
        }

        private static List<int> BookDurations(Book book)
        {
            var durations = new List<int>();
            if (book.DurationMinutes > 0)
            {
                durations.Add(book.DurationMinutes.Value * 60);
            }

            durations.AddRange(SafeEditions(book)
                .Where(edition => edition?.DurationSeconds > 0 && !edition.IsEbook)
                .Select(edition => edition.DurationSeconds.Value));

            return durations;
        }

        private static bool DurationsAgree(int seconds, List<int> durations)
        {
            return durations.Any(duration => Math.Abs(duration - seconds) <= Math.Max(DurationSlackSeconds, duration * 0.015));
        }

        private static int TotalDurationSeconds(IEnumerable<LocalBook> files)
        {
            return files.Where(file => file.DurationSeconds > 0).Sum(file => file.DurationSeconds.Value);
        }

        private static IEnumerable<string> TitleTagValues(LocalBook file)
        {
            var tags = file?.RawTags?.AllTags;
            if (tags == null)
            {
                return Enumerable.Empty<string>();
            }

            return tags
                .Where(pair => pair.Value != null && TitleTagKeys.Contains(pair.Key, StringComparer.OrdinalIgnoreCase))
                .SelectMany(pair => pair.Value)
                .Where(value => !string.IsNullOrWhiteSpace(value))
                .Select(value => value.Trim());
        }

        private static IEnumerable<string> AllTagValues(LocalBook file)
        {
            return file?.RawTags?.AllTags?.Values.Where(values => values != null).SelectMany(values => values) ?? Enumerable.Empty<string>();
        }

        private static IEnumerable<string> FolderAndFileNames(LocalBook file)
        {
            if (string.IsNullOrWhiteSpace(file?.Path))
            {
                yield break;
            }

            yield return Path.GetFileNameWithoutExtension(file.Path);
            var folder = Path.GetDirectoryName(file.Path);
            for (var i = 0; i < 2 && !string.IsNullOrWhiteSpace(folder); i++)
            {
                yield return Path.GetFileName(folder);
                folder = Path.GetDirectoryName(folder);
            }
        }
    }
}
