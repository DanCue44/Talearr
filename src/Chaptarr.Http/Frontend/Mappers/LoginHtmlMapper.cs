using System;
using System.IO;
using System.Text;
using NLog;
using NzbDrone.Common.Disk;
using NzbDrone.Common.EnvironmentInfo;
using NzbDrone.Core.Configuration;

namespace Chaptarr.Http.Frontend.Mappers
{
    public class LoginHtmlMapper : HtmlMapperBase
    {
        private readonly IConfigFileProvider _configFileProvider;
        private readonly NzbDrone.Core.Talearr.Look.ITalearrLookService _look;
        private readonly string _classicUiFolder;

        public LoginHtmlMapper(IAppFolderInfo appFolderInfo,
                               IDiskProvider diskProvider,
                               Lazy<ICacheBreakerProvider> cacheBreakProviderFactory,
                               IConfigFileProvider configFileProvider,
                               Logger logger,
                               NzbDrone.Core.Talearr.Look.ITalearrLookService look = null)
            : base(diskProvider, cacheBreakProviderFactory, logger)
        {
            _configFileProvider = configFileProvider;
            _look = look;
            _classicUiFolder = Path.Combine(appFolderInfo.StartUpFolder, configFileProvider.UiFolder);
            HtmlPath = Path.Combine(_classicUiFolder, "login.html");
            UrlBase = configFileProvider.UrlBase;
        }

        public override string Map(string resourceUrl)
        {
            // Talearr: the sign-in page of the look this install shows.
            HtmlPath = Path.Combine(_look?.ResolveUiFolder(_classicUiFolder) ?? _classicUiFolder, "login.html");
            return HtmlPath;
        }

        protected override Stream GetContentStream(string filePath)
        {
            var text = GetHtmlText();
            text = text.Replace("__AUTH_METHOD__", _configFileProvider.AuthenticationMethod.ToString().ToLowerInvariant());

            var stream = new MemoryStream();
            var writer = new StreamWriter(stream, Encoding.UTF8);
            writer.Write(text);
            writer.Flush();
            stream.Position = 0;
            return stream;
        }

        public override bool CanHandle(string resourceUrl)
        {
            return resourceUrl.StartsWith("/login");
        }
    }
}
