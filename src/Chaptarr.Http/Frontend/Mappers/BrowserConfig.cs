using System.IO;
using NLog;
using NzbDrone.Common.Disk;
using NzbDrone.Common.EnvironmentInfo;
using NzbDrone.Core.Configuration;

namespace Chaptarr.Http.Frontend.Mappers
{
    public class BrowserConfig : StaticResourceMapperBase
    {
        private readonly IAppFolderInfo _appFolderInfo;
        private readonly NzbDrone.Core.Talearr.Look.ITalearrLookService _look;
        private readonly IConfigFileProvider _configFileProvider;

        public BrowserConfig(IAppFolderInfo appFolderInfo, IDiskProvider diskProvider, IConfigFileProvider configFileProvider, Logger logger, NzbDrone.Core.Talearr.Look.ITalearrLookService look = null)
            : base(diskProvider, logger)
        {
            _look = look;
            _appFolderInfo = appFolderInfo;
            _configFileProvider = configFileProvider;
        }

        public override string Map(string resourceUrl)
        {
            var path = resourceUrl.Replace('/', Path.DirectorySeparatorChar);
            path = path.Trim(Path.DirectorySeparatorChar);

            return Path.ChangeExtension(Path.Combine(GetAllowedRoot(resourceUrl), path), "xml");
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
            return resourceUrl.StartsWith("/Content/Images/Icons/browserconfig");
        }
    }
}
