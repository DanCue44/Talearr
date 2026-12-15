using System;
using System.Collections.Generic;
using System.Linq;
using NzbDrone.Core.Books;
using NzbDrone.Core.Parser;

namespace NzbDrone.Core.Talearr.Catalog
{
    /// <summary>
    /// Talearr #17: finds book rows that are a copy of another row of the same book.
    ///
    /// Hardcover gained a book per audiobook listing, titled with the series place ("On The
    /// Shoulders of Titans: Arcane Ascension, Book 2") or like a Hardcover duplicate ("The Land:
    /// Monsters: A LitRPG Saga"). Talearr 0.18.84 and earlier added each as a second row, and the
    /// edition re-home of the refresh then moved the files of the book onto it, leaving the
    /// original row Missing. The mapper now folds those listings into the book
    /// (TalearrHardcoverMapper.FoldListingCopies), so the server's book carries the listing's id
    /// as an alias and matches both rows.
    ///
    /// A pair is the row with the server book's own work id (the target) and a row that matches
    /// the server book only through an alias, of the same media type, whose title is the target's
    /// title with more after it (the source). Rows the refresh keeps as separate local copies
    /// (pinned: manual adds, recording copies, rows held to one edition) are never a source. The caller
    /// merges each source into its target, which keeps the target row, its monitoring and
    /// history, and moves the files. Nothing is written to the database here.
    /// </summary>
    public static class TalearrListingCopyRepair
    {
        public static List<(Book Target, Book Source)> FindPairs(IReadOnlyCollection<Book> localBooks, IEnumerable<Book> remoteBooks, Func<Book, bool> isPinned)
        {
            var pairs = new List<(Book Target, Book Source)>();
            if (localBooks == null || localBooks.Count < 2 || remoteBooks == null)
            {
                return pairs;
            }

            var locals = localBooks.Where(b => b != null && b.Id > 0).GroupBy(b => b.Id).Select(g => g.First()).ToList();
            var localWork = locals.ToDictionary(b => b.Id, BookIdentity.GetStableWorkProviderIdentityTokens);
            var taken = new HashSet<int>();

            foreach (var remote in remoteBooks.Where(r => r != null))
            {
                var own = BookIdentity.GetStableWorkProviderIdentityTokens(new Book
                {
                    HardcoverBookId = remote.HardcoverBookId,
                    GoodreadsWorkId = remote.GoodreadsWorkId,
                    OpenLibraryWorkId = remote.OpenLibraryWorkId
                });

                var all = BookIdentity.GetStableWorkProviderIdentityTokens(remote);
                if (own.Count == 0 || all.Count <= own.Count)
                {
                    // No alias, so no row can match it only through one
                    continue;
                }

                var matches = locals
                    .Where(local => local.MediaType == remote.MediaType && !taken.Contains(local.Id) && localWork[local.Id].Overlaps(all))
                    .ToList();
                if (matches.Count < 2)
                {
                    continue;
                }

                var targets = matches.Where(local => localWork[local.Id].Overlaps(own)).ToList();
                if (targets.Count != 1)
                {
                    continue;
                }

                var target = targets[0];
                var targetTitle = TalearrTitleNormalizer.NormalizeFull(target.Title);
                if (targetTitle.Length == 0)
                {
                    continue;
                }

                foreach (var source in matches.Where(local => local.Id != target.Id))
                {
                    var sourceTitle = TalearrTitleNormalizer.NormalizeFull(source.Title);
                    if (!sourceTitle.StartsWith(targetTitle + " ", StringComparison.Ordinal) ||
                        (isPinned != null && isPinned(source)))
                    {
                        continue;
                    }

                    pairs.Add((target, source));
                    taken.Add(source.Id);
                }

                taken.Add(target.Id);
            }

            return pairs;
        }
    }
}
