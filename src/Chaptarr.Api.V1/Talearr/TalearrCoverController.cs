using System.Collections.Generic;
using System.IO;
using System.Linq;
using Chaptarr.Http;
using Microsoft.AspNetCore.Mvc;
using NzbDrone.Core.Books;
using NzbDrone.Core.Datastore;
using NzbDrone.Core.MediaCover;
using NzbDrone.Core.Talearr.Covers;

namespace Chaptarr.Api.V1.Talearr
{
    public class TalearrCoverResource
    {
        public int BookId { get; set; }
        public string Term { get; set; }

        // Null when the book shows its edition's cover.
        public string ChosenUrl { get; set; }
        public List<TalearrCoverOption> Covers { get; set; } = new List<TalearrCoverOption>();
        public List<string> FailedSources { get; set; } = new List<string>();
    }

    public class TalearrCoverChange
    {
        public string Url { get; set; }
    }

    // Talearr: the Change Cover window. GET lists covers (?term= searches for something else than
    // the title and author), PUT { "url": "..." } picks one, DELETE goes back to the edition's
    // cover. A cover belongs to one book row, so the audiobook and the ebook have their own.
    [V1ApiController("talearr/cover")]
    public class TalearrCoverController : Controller
    {
        // Room for the form around a 20 MB image.
        private const long UploadLimitBytes = TalearrCoverUpload.MaximumBytes + (1024 * 1024);

        private readonly IBookService _bookService;
        private readonly IAuthorService _authorService;
        private readonly ITalearrCoverSearchService _search;
        private readonly ITalearrCoverChoiceService _choices;
        private readonly ITalearrCoverEditor _editor;
        private readonly IMediaCoverProxy _proxy;

        public TalearrCoverController(IBookService bookService,
                                      IAuthorService authorService,
                                      ITalearrCoverSearchService search,
                                      ITalearrCoverChoiceService choices,
                                      ITalearrCoverEditor editor,
                                      IMediaCoverProxy proxy)
        {
            _bookService = bookService;
            _authorService = authorService;
            _search = search;
            _choices = choices;
            _editor = editor;
            _proxy = proxy;
        }

        [HttpGet("{bookId:int}")]
        public ActionResult<TalearrCoverResource> Get(int bookId, [FromQuery] string term = null)
        {
            var book = FindBook(bookId);
            if (book == null)
            {
                return UnknownBook();
            }

            var result = _search.Search(book, book.Author?.Name, term);
            foreach (var cover in result.Covers)
            {
                cover.PreviewUrl = _proxy.RegisterUrl(cover.PreviewUrl);
            }

            return new TalearrCoverResource
            {
                BookId = bookId,
                Term = result.Term,
                ChosenUrl = _choices.GetUrl(bookId),
                Covers = result.Covers,
                FailedSources = result.FailedSources
            };
        }

        [HttpPut("{bookId:int}")]
        public ActionResult<TalearrCoverResource> Set(int bookId, [FromBody] TalearrCoverChange body)
        {
            var book = FindBook(bookId);
            return book == null ? UnknownBook() : Changed(bookId, _editor.Set(book, body?.Url));
        }

        // An image file from the browser, as the multipart field "file".
        [HttpPost("{bookId:int}/upload")]
        [RequestSizeLimit(UploadLimitBytes)]
        [RequestFormLimits(MultipartBodyLengthLimit = UploadLimitBytes)]
        public ActionResult<TalearrCoverResource> Upload(int bookId)
        {
            var book = FindBook(bookId);
            if (book == null)
            {
                return UnknownBook();
            }

            var file = Request.Form.Files.FirstOrDefault();
            if (file == null || file.Length == 0)
            {
                return Changed(bookId, "Choose an image file");
            }

            if (file.Length > TalearrCoverUpload.MaximumBytes)
            {
                return Changed(bookId, "That file is larger than 20 MB");
            }

            using var memory = new MemoryStream();
            using (var stream = file.OpenReadStream())
            {
                stream.CopyTo(memory);
            }

            return Changed(bookId, _editor.SetUpload(book, memory.ToArray()));
        }

        [HttpDelete("{bookId:int}")]
        public ActionResult<TalearrCoverResource> Clear(int bookId)
        {
            var book = FindBook(bookId);
            return book == null ? UnknownBook() : Changed(bookId, _editor.Clear(book));
        }

        private ActionResult<TalearrCoverResource> Changed(int bookId, string problem)
        {
            if (problem != null)
            {
                return BadRequest(new TalearrBookDetailsProblem { Message = problem });
            }

            return new TalearrCoverResource { BookId = bookId, ChosenUrl = _choices.GetUrl(bookId) };
        }

        private ActionResult<TalearrCoverResource> UnknownBook()
        {
            return NotFound(new TalearrBookDetailsProblem { Message = "Book not found" });
        }

        private Book FindBook(int bookId)
        {
            try
            {
                var book = _bookService.GetBook(bookId);
                book.Author ??= _authorService.GetAuthor(book.AuthorId);
                return book;
            }
            catch (ModelNotFoundException)
            {
                return null;
            }
        }
    }
}
