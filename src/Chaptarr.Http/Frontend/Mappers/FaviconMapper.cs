using System.IO;
using NLog;
using NzbDrone.Common.Disk;
using NzbDrone.Common.EnvironmentInfo;
using NzbDrone.Core.Configuration;

namespace Chaptarr.Http.Frontend.Mappers
{
    public class FaviconMapper : StaticResourceMapperBase
    {
        private readonly IAppFolderInfo _appFolderInfo;
        private readonly NzbDrone.Core.Talearr.Look.ITalearrLookService _look;
        private readonly IConfigFileProvider _configFileProvider;

        public FaviconMapper(IAppFolderInfo appFolderInfo, IDiskProvider diskProvider, IConfigFileProvider configFileProvider, Logger logger, NzbDrone.Core.Talearr.Look.ITalearrLookService look = null)
            : base(diskProvider, logger)
        {
            _look = look;
            _appFolderInfo = appFolderInfo;
            _configFileProvider = configFileProvider;
        }

        public override string Map(string resourceUrl)
        {
            // Talearr: serve the real transparent ICO. Safari falls back to /favicon.ico when it
            // cannot use the SVG tab icon, and an SVG here showed up as a blank white tile.
            var path = Path.Combine("Content", "Images", "Icons", "favicon.ico");

            return Path.Combine(UiFolder(), path);
        }

        protected override string GetAllowedRoot(string resourceUrl)
        {
            return UiFolder();
        }

        // Talearr: the classic look, or the new look inside it when that is chosen.
        private string UiFolder()
        {
            var classic = Path.Combine(_appFolderInfo.StartUpFolder, _configFileProvider.UiFolder);
            return _look?.ResolveUiFolder(classic) ?? classic;
        }

        public override bool CanHandle(string resourceUrl)
        {
            return resourceUrl.Equals("/favicon.ico");
        }
    }
}
