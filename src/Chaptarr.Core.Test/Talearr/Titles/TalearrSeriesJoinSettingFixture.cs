using NUnit.Framework;
using NzbDrone.Core.HealthCheck.Checks;
using NzbDrone.Core.Talearr.Titles;

namespace Chaptarr.Core.Test.Talearr.Titles
{
    // #29: Join Same Name Series is on by default, and the one-time notice shows only to a library
    // on Talearr's source with authors, until Settings > Metadata is opened.
    [TestFixture]
    public class TalearrSeriesJoinSettingFixture
    {
        [Test]
        public void joining_is_on_by_default_and_survives_a_clone()
        {
            Assert.That(TalearrTitleSettings.Default.JoinSameNameSeries, Is.True);

            var off = new TalearrTitleSettings { JoinSameNameSeries = false };
            Assert.That(off.Clone().JoinSameNameSeries, Is.False);
        }

        [TestCase(false, true, true, ExpectedResult = true)]
        [TestCase(true, true, true, ExpectedResult = false)]
        [TestCase(false, false, true, ExpectedResult = false)]
        [TestCase(false, true, false, ExpectedResult = false)]
        public bool notice_shows_only_when_unseen_on_talearr_source_with_authors(bool seen, bool talearrSource, bool hasAuthors)
        {
            return TalearrSeriesJoinNoticeCheck.ShouldShow(() => seen, () => talearrSource, () => hasAuthors);
        }

        [Test]
        public void notice_stays_hidden_when_a_check_fails()
        {
            Assert.That(TalearrSeriesJoinNoticeCheck.ShouldShow(() => false, () => throw new System.Exception("db"), () => true), Is.False);
        }
    }
}
