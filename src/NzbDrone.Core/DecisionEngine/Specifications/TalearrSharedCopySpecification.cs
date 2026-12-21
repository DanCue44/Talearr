using System.Linq;
using NLog;
using NzbDrone.Core.IndexerSearch.Definitions;
using NzbDrone.Core.Parser.Model;
using NzbDrone.Core.Talearr.SharedCopies;

namespace NzbDrone.Core.DecisionEngine.Specifications
{
    // Talearr: a book by two authors that already has its file under the other author is in the
    // library, so the listing without the file does not download the book a second time.
    public class TalearrSharedCopySpecification : IDecisionEngineSpecification
    {
        private readonly ITalearrSharedCopyService _sharedCopies;
        private readonly Logger _logger;

        public TalearrSharedCopySpecification(ITalearrSharedCopyService sharedCopies, Logger logger)
        {
            _sharedCopies = sharedCopies;
            _logger = logger;
        }

        public SpecificationPriority Priority => SpecificationPriority.Default;
        public RejectionType Type => RejectionType.Permanent;

        public Decision IsSatisfiedBy(RemoteBook subject, SearchCriteriaBase searchCriteria)
        {
            var books = subject?.Books?.Where(b => b != null && b.Id > 0).ToList();
            if (books == null || books.Count == 0)
            {
                return Decision.Accept();
            }

            var owners = _sharedCopies.FindOwners(books.Select(b => b.Id));

            // A release that also carries a book the library lacks is still wanted.
            if (owners.Count == 0 || books.Any(b => !owners.ContainsKey(b.Id)))
            {
                return Decision.Accept();
            }

            var owner = owners[books[0].Id];
            _logger.Debug("'{0}' is already in the library under {1}; not grabbing it again", books[0].Title, owner.OwnerAuthorName);
            return Decision.Reject($"Already in your library under {owner.OwnerAuthorName}");
        }
    }
}
