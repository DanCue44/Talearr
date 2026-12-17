using System.Net;
using NzbDrone.Core.Exceptions;

namespace NzbDrone.Core.Talearr.MetadataProfiles
{
    // Talearr (#30): the metadata profile turned down every edition of a requested book. The API
    // answers 400 with the reason as its message, which Add Book shows.
    public class TalearrProfileRejectedException : NzbDroneClientException
    {
        public TalearrProfileRejectedException(string reason)
            : base(HttpStatusCode.BadRequest, Escape(reason))
        {
            Reason = reason;
        }

        public string Reason { get; }

        private static string Escape(string reason)
        {
            return (reason ?? string.Empty).Replace("{", "{{").Replace("}", "}}");
        }
    }
}
