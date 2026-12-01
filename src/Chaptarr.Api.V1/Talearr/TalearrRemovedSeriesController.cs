using System.Collections.Generic;
using Chaptarr.Http;
using Microsoft.AspNetCore.Mvc;
using NzbDrone.Core.Talearr.RemovedSeries;

namespace Chaptarr.Api.V1.Talearr
{
    public class TalearrRemoveSeriesBody
    {
        public int SeriesId { get; set; }
        public int AuthorId { get; set; }
    }

    // Talearr: Remove series on an author page, under /api/v1/talearr/removedseries. A removed
    // series is kept out of every refresh until it is restored; restoring brings it back on the
    // author's next refresh.
    [V1ApiController("talearr/removedseries")]
    public class TalearrRemovedSeriesController : Controller
    {
        private readonly ITalearrRemovedSeriesService _removedSeriesService;

        public TalearrRemovedSeriesController(ITalearrRemovedSeriesService removedSeriesService)
        {
            _removedSeriesService = removedSeriesService;
        }

        [HttpGet]
        public List<TalearrRemovedSeriesEntry> GetForAuthor(int authorId)
        {
            return _removedSeriesService.GetForAuthor(authorId);
        }

        [HttpPost]
        public ActionResult<TalearrRemoveSeriesResult> Remove([FromBody] TalearrRemoveSeriesBody body)
        {
            var result = _removedSeriesService.Remove(body?.SeriesId ?? 0, body?.AuthorId ?? 0);
            switch (result.Status)
            {
                case TalearrRemoveSeriesStatus.Removed:
                    return result;
                case TalearrRemoveSeriesStatus.NotFound:
                    return NotFound(new TalearrBookDetailsProblem { Message = result.Message });
                default:
                    return BadRequest(new TalearrBookDetailsProblem { Message = result.Message });
            }
        }

        [HttpDelete("{id:int}")]
        public ActionResult Restore(int id)
        {
            return _removedSeriesService.Restore(id) ? Ok() : NotFound(new TalearrBookDetailsProblem { Message = $"Removed series {id} not found" });
        }
    }
}
