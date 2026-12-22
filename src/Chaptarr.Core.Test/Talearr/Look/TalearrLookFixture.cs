using System;
using System.IO;
using System.Reflection;
using Chaptarr.Core.Test.Talearr.ContentFilter;
using NLog;
using NUnit.Framework;
using NzbDrone.Core.Configuration;
using NzbDrone.Core.Talearr.Look;

namespace Chaptarr.Core.Test.Talearr.Look
{
    [TestFixture]
    public class TalearrLookFixture
    {
        private string _uiFolder;
        private IConfigRepository _repository;

        [SetUp]
        public void SetUp()
        {
            _uiFolder = Path.Combine(TestContext.CurrentContext.WorkDirectory, "talearr-look-" + Guid.NewGuid().ToString("N"), "UI");
            Directory.CreateDirectory(_uiFolder);
            _repository = DispatchProxy.Create<IConfigRepository, ContentFilterConfigProxy>();
        }

        [TearDown]
        public void TearDown()
        {
            Directory.Delete(Path.GetDirectoryName(_uiFolder), true);
        }

        private TalearrLookService Service() => new TalearrLookService(_repository, LogManager.GetLogger("TalearrTest"));

        private void AddNewLook()
        {
            Directory.CreateDirectory(Path.Combine(_uiFolder, "new"));
            File.WriteAllText(Path.Combine(_uiFolder, "new", "index.html"), "<html></html>");
        }

        [Test]
        public void an_install_should_show_the_classic_look_until_someone_picks_the_new_one()
        {
            AddNewLook();

            Assert.That(Service().Get(), Is.EqualTo("classic"));
            Assert.That(Service().ResolveUiFolder(_uiFolder), Is.EqualTo(_uiFolder));
        }

        [Test]
        public void the_new_look_should_be_served_once_picked_and_stay_after_a_restart()
        {
            AddNewLook();

            Assert.That(Service().Save("New"), Is.EqualTo("new"));

            var restarted = Service();
            Assert.That(restarted.Get(), Is.EqualTo("new"));
            Assert.That(restarted.ResolveUiFolder(_uiFolder), Is.EqualTo(Path.Combine(_uiFolder, "new")));

            Assert.That(restarted.Save("classic"), Is.EqualTo("classic"));
            Assert.That(restarted.ResolveUiFolder(_uiFolder), Is.EqualTo(_uiFolder));
        }

        [Test]
        public void an_install_without_the_new_look_should_keep_showing_classic()
        {
            var service = Service();
            service.Save("new");

            Assert.That(service.IsNewLookAvailable(_uiFolder), Is.False);
            Assert.That(service.ResolveUiFolder(_uiFolder), Is.EqualTo(_uiFolder));
        }

        [TestCase(null)]
        [TestCase("")]
        [TestCase("banana")]
        public void an_unknown_value_should_mean_classic(string look)
        {
            Assert.That(Service().Save(look), Is.EqualTo("classic"));
        }
    }
}
