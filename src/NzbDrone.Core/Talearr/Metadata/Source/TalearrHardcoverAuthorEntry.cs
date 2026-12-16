using System;
using System.Collections.Generic;
using System.Linq;

namespace NzbDrone.Core.Talearr.Metadata.Source
{
    // Talearr #29: Hardcover can hold a second, broken entry for an author, such as
    // "Nathan Hystad, Nathan Hystad" (1 book) next to "Nathan Hystad" (96 books). These rules
    // tell whether a Hardcover entry is a doubtful stand-in for a library author, and which
    // entry is the proper one.
    public static class TalearrHardcoverAuthorEntry
    {
        // "Nathan Hystad, Nathan Hystad" and "Nathan Hystad Nathan Hystad": the name written
        // twice. A one-word name written twice ("Moby Moby") is not counted.
        public static bool IsDoubledName(string name)
        {
            var tokens = Tokens(name);
            if (tokens.Length < 4 || tokens.Length % 2 != 0)
            {
                return false;
            }

            var half = tokens.Length / 2;
            for (var i = 0; i < half; i++)
            {
                if (!string.Equals(tokens[i], tokens[i + half], StringComparison.Ordinal))
                {
                    return false;
                }
            }

            return true;
        }

        // The name written once: "Nathan Hystad, Nathan Hystad" gives "Nathan Hystad". Other
        // names come back trimmed.
        public static string SingleName(string name)
        {
            var trimmed = (name ?? string.Empty).Trim();
            if (!IsDoubledName(trimmed))
            {
                return trimmed;
            }

            var comma = trimmed.IndexOf(',');
            if (comma > 0)
            {
                var first = trimmed.Substring(0, comma).Trim();
                if (string.Equals(Normalize(first), Normalize(trimmed.Substring(comma + 1)), StringComparison.Ordinal))
                {
                    return first;
                }
            }

            var words = trimmed.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
            return words.Length % 2 == 0 ? string.Join(" ", words.Take(words.Length / 2)).TrimEnd(',') : trimmed;
        }

        // Same person by name: equal after normalizing, or one only adds middle names
        // (TalearrAuthorNameMatch.SameAuthor). A doubled name never matches a plain one.
        public static bool NamesMatch(string a, string b)
        {
            var na = Normalize(a);
            var nb = Normalize(b);
            if (na.Length == 0 || nb.Length == 0)
            {
                return false;
            }

            if (IsDoubledName(a) != IsDoubledName(b))
            {
                return false;
            }

            return TalearrAuthorNameMatch.SameAuthor(na, nb);
        }

        // A Hardcover entry is doubtful for a library author when its name is a doubled name, or
        // when it does not match the library name (written once, for an author already renamed
        // to the doubled name).
        public static bool IsDoubtfulEntry(string libraryName, string entryName)
        {
            if (string.IsNullOrWhiteSpace(libraryName) || string.IsNullOrWhiteSpace(entryName))
            {
                return false;
            }

            return IsDoubledName(entryName) || !NamesMatch(SingleName(libraryName), entryName);
        }

        // The proper entry among Hardcover authors with the expected name: not the current
        // entry, not a doubled name, the same name, and more books than the current entry.
        // When several qualify, the largest wins only with at least twice the books of the
        // next one; otherwise there is no clear answer and null comes back.
        public static HardcoverAuthorSignature PickProperEntry(string expectedName, HardcoverAuthorSignature current, IEnumerable<HardcoverAuthorSignature> candidates)
        {
            if (string.IsNullOrWhiteSpace(expectedName) || IsDoubledName(expectedName))
            {
                return null;
            }

            var currentId = current?.AuthorId ?? 0;
            var currentBooks = current?.BooksCount ?? 0;
            var matching = (candidates ?? Enumerable.Empty<HardcoverAuthorSignature>())
                .Where(c => c != null && c.AuthorId > 0 && c.AuthorId != currentId)
                .Where(c => !IsDoubledName(c.Name) && NamesMatch(expectedName, c.Name))
                .GroupBy(c => c.AuthorId)
                .Select(g => g.First())
                .OrderByDescending(c => c.BooksCount)
                .ToList();

            if (matching.Count == 0)
            {
                return null;
            }

            var best = matching[0];
            if (best.BooksCount <= currentBooks)
            {
                return null;
            }

            if (matching.Count > 1 && best.BooksCount < matching[1].BooksCount * 2)
            {
                return null;
            }

            return best;
        }

        // Hardcover slugs are the name in lower case with words joined by hyphens.
        public static string Slug(string name)
        {
            return string.Join("-", Tokens(name));
        }

        private static string Normalize(string value)
        {
            return TalearrSourceGapFill.Normalize(value);
        }

        private static string[] Tokens(string name)
        {
            return Normalize(name).Split(' ', StringSplitOptions.RemoveEmptyEntries);
        }
    }
}
