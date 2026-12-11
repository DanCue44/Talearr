using NzbDrone.Core.Books.Services;

namespace NzbDrone.Core.Books
{
    // Talearr: a book requested for an author already in the library goes into that author's
    // own root folder, whatever folder the request names.
    //
    // The add window remembers the last root folder picked in any add, and other clients may
    // send one too. For an author that exists that folder was never used for the files, but it
    // was still checked, so a remembered folder that had since been removed from Talearr made
    // the add fail with "Selected root folder ... is not configured". The author's own folder
    // replaces it here, before the check. An author with no folder yet for the requested media
    // type keeps the requested one, because that request is what sets it.
    public static class TalearrExistingAuthorRootFolders
    {
        public static MonitoringConfig Apply(MonitoringConfig config, Author existingAuthor, BookMediaType mediaType)
        {
            if (config == null || existingAuthor == null)
            {
                return config;
            }

            if (mediaType == BookMediaType.Audiobook)
            {
                if (!string.IsNullOrWhiteSpace(existingAuthor.AudiobookRootFolderPath))
                {
                    config.AudiobookRootFolderPath = existingAuthor.AudiobookRootFolderPath;
                }
            }
            else if (!string.IsNullOrWhiteSpace(existingAuthor.EbookRootFolderPath))
            {
                config.EbookRootFolderPath = existingAuthor.EbookRootFolderPath;
            }

            return config;
        }

        // Splits "hc:287579" into its provider and id; null parts when it has no prefix.
        public static (string Provider, string Id) SplitProviderId(string providerId)
        {
            var colon = providerId?.IndexOf(':') ?? -1;
            if (colon <= 0 || colon == providerId.Length - 1)
            {
                return (null, null);
            }

            return (providerId.Substring(0, colon).Trim().ToLowerInvariant(), providerId.Substring(colon + 1).Trim());
        }
    }
}
