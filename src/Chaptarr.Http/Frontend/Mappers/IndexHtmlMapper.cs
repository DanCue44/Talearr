using System;
using System.IO;
using Microsoft.AspNetCore.Mvc;
using NLog;
using NzbDrone.Common.Disk;
using NzbDrone.Common.EnvironmentInfo;
using NzbDrone.Core.Configuration;

namespace Chaptarr.Http.Frontend.Mappers
{
    public class IndexHtmlMapper : HtmlMapperBase
    {
        private readonly IConfigFileProvider _configFileProvider;
        private readonly NzbDrone.Core.Talearr.Look.ITalearrLookService _look;
        private readonly string _classicUiFolder;

        public IndexHtmlMapper(IAppFolderInfo appFolderInfo,
                               IDiskProvider diskProvider,
                               IConfigFileProvider configFileProvider,
                               Lazy<ICacheBreakerProvider> cacheBreakProviderFactory,
                               Logger logger,
                               NzbDrone.Core.Talearr.Look.ITalearrLookService look = null)
            : base(diskProvider, cacheBreakProviderFactory, logger)
        {
            _configFileProvider = configFileProvider;

            _look = look;
            _classicUiFolder = Path.Combine(appFolderInfo.StartUpFolder, _configFileProvider.UiFolder);
            HtmlPath = Path.Combine(_classicUiFolder, "index.html");
            UrlBase = configFileProvider.UrlBase;
        }

        public override string Map(string resourceUrl)
        {
            // Talearr: the page of the look this install shows (classic, or the new look).
            HtmlPath = Path.Combine(_look?.ResolveUiFolder(_classicUiFolder) ?? _classicUiFolder, "index.html");
            return HtmlPath;
        }

        public override bool CanHandle(string resourceUrl)
        {
            resourceUrl = resourceUrl.ToLowerInvariant();

            return !resourceUrl.StartsWith("/content") &&
                   !resourceUrl.StartsWith("/mediacover") &&
                   !resourceUrl.Contains(".") &&
                   !resourceUrl.StartsWith("/login");
        }
    }
}
