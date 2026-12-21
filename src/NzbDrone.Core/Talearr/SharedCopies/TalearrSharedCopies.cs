using System.Collections.Generic;
using System.Linq;
using NzbDrone.Core.Books;

namespace NzbDrone.Core.Talearr.SharedCopies
{
    // Talearr: a book by two authors is listed once under each author who is in the library, and
    // a file belongs to one of those listings only. The listing without the file is not missing:
    // the book is in the library under the other author. The listings are the same book when
    // they share the Hardcover book id and the format.
    public class TalearrSharedCopy
    {
        public int BookId { get; set; }
        public int OwnerBookId { get; set; }
        public string OwnerTitleSlug { get; set; }
        public int OwnerAuthorId { get; set; }
        public string OwnerAuthorName { get; set; }
        public string OwnerAuthorTitleSlug { get; set; }
    }

    public static class TalearrSharedCopySql
    {
        // True for a row of {books} with no file of its own whose book has a file under another author.
        public static string OwnedElsewhere(string books)
        {
            return $@"(NOT EXISTS (SELECT 1 FROM ""Editions"" shared_own_e
                                INNER JOIN ""BookFiles"" shared_own_f ON shared_own_f.""EditionId"" = shared_own_e.""Id""
                                WHERE shared_own_e.""BookId"" = {books}.""Id"")
                AND {HeldByOtherAuthor(books)})";
        }

        // True for a row of {books} whose book has a file under another author, whether or not
        // the row has a file of its own.
        public static string HeldByOtherAuthor(string books)
        {
            return $@"({books}.""HardcoverBookId"" IS NOT NULL AND {books}.""HardcoverBookId"" <> ''
                AND EXISTS (SELECT 1 FROM ""Books"" shared_b
                            INNER JOIN ""Editions"" shared_e ON shared_e.""BookId"" = shared_b.""Id""
                            INNER JOIN ""BookFiles"" shared_f ON shared_f.""EditionId"" = shared_e.""Id""
                            WHERE shared_b.""HardcoverBookId"" = {books}.""HardcoverBookId""
                              AND shared_b.""MediaType"" = {books}.""MediaType""
                              AND shared_b.""AuthorId"" <> {books}.""AuthorId""))";
        }
    }

    public interface ITalearrSharedCopyService
    {
        // The listing that holds the file, for each given book that has none of its own.
        IReadOnlyDictionary<int, TalearrSharedCopy> FindOwners(IEnumerable<int> bookIds);
    }

    public class TalearrSharedCopyService : ITalearrSharedCopyService
    {
        private readonly IBookRepository _bookRepository;

        public TalearrSharedCopyService(IBookRepository bookRepository)
        {
            _bookRepository = bookRepository;
        }

        public IReadOnlyDictionary<int, TalearrSharedCopy> FindOwners(IEnumerable<int> bookIds)
        {
            var ids = bookIds?.Where(id => id > 0).Distinct().ToArray() ?? new int[0];
            if (ids.Length == 0)
            {
                return new Dictionary<int, TalearrSharedCopy>();
            }

            return _bookRepository.GetSharedCopyOwners(ids);
        }
    }
}
