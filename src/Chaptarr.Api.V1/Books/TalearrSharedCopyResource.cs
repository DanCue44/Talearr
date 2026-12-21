namespace Chaptarr.Api.V1.Books
{
    // Talearr: the listing that holds the file of a book by two authors.
    public class TalearrSharedCopyResource
    {
        public int BookId { get; set; }
        public string BookTitleSlug { get; set; }
        public int AuthorId { get; set; }
        public string AuthorName { get; set; }
        public string AuthorTitleSlug { get; set; }
    }
}
