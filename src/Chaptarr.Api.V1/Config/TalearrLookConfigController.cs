using System.IO;
using Chaptarr.Http;
using Chaptarr.Http.REST;
using Microsoft.AspNetCore.Mvc;
using NzbDrone.Common.EnvironmentInfo;
using NzbDrone.Core.Configuration;
using NzbDrone.Core.Talearr.Look;
using NzbDrone.Http.REST.Attributes;

namespace Chaptarr.Api.V1.Config
{
    public class TalearrLookConfigResource : RestResource
    {
        // classic or new
        public string Look { get; set; }

        // False on an install whose image has no new look (an older build of the interface).
        public bool NewLookAvailable { get; set; }
    }

    // Talearr: Settings > UI > Look. A new route; stored by TalearrLookService as the row
    // talearr.ui.look in the Config table. The page reloads after a change, because the two
    // looks are two builds of the interface.
    [V1ApiController("config/talearrlook")]
    public class TalearrLookConfigController : RestController<TalearrLookConfigResource>
    {
        private readonly ITalearrLookService _lookService;
        private readonly string _classicUiFolder;

        public TalearrLookConfigController(ITalearrLookService lookService, IAppFolderInfo appFolderInfo, IConfigFileProvider configFileProvider)
        {
            _lookService = lookService;
            _classicUiFolder = Path.Combine(appFolderInfo.StartUpFolder, configFileProvider.UiFolder);
        }

        protected override TalearrLookConfigResource GetResourceById(int id)
        {
            return GetConfig();
        }

        [HttpGet]
        public TalearrLookConfigResource GetConfig()
        {
            return ToResource(_lookService.Get());
        }

        [RestPutById]
        public ActionResult<TalearrLookConfigResource> SaveConfig([FromBody] TalearrLookConfigResource resource)
        {
            return Accepted(ToResource(_lookService.Save(resource?.Look)));
        }

        private TalearrLookConfigResource ToResource(string look)
        {
            return new TalearrLookConfigResource
            {
                Id = 1,
                Look = look,
                NewLookAvailable = _lookService.IsNewLookAvailable(_classicUiFolder)
            };
        }
    }
}
