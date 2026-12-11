using System.Collections;
using System.Reflection;
using NUnit.Framework;
using TarotUnity.UI;
using UnityEngine;

namespace TarotUnity.Tests.EditMode
{
    public sealed class RitualStaticLayoutTests
    {
        [TestCase("cover", 1280, 720, "StartReadingButton", 518.718f, 497.016f, 242.564f, 60.104f)]
        [TestCase("cover", 1024, 768, "StartReadingButton", 415.012f, 532.672f, 193.976f, 53.448f)]
        [TestCase("cover", 1280, 720, "QuitButton", 597.833f, 578.660f, 84.334f, 47f)]
        [TestCase("cover", 1024, 768, "QuitButton", 474.480f, 609.100f, 75.040f, 43f)]
        [TestCase("question", 1280, 720, "RitualQuestionLabel", 179.920f, 230.760f, 920.160f, 62f)]
        [TestCase("question", 1024, 768, "RitualQuestionLabel", 144.080f, 269.100f, 735.840f, 50f)]
        [TestCase("question", 1280, 720, "QuestionInput", 179.920f, 322.916f, 920.160f, 91.516f)]
        [TestCase("question", 1024, 768, "QuestionInput", 144.080f, 351.272f, 735.840f, 85.492f)]
        [TestCase("question", 1280, 720, "DrawButton", 510.539f, 458.948f, 258.923f, 65.104f)]
        [TestCase("question", 1024, 768, "DrawButton", 408.471f, 484.256f, 207.057f, 57.448f)]
        [TestCase("spread", 1280, 720, "ThreeCardButton/Title", 507.938f, 415.266f, 264.125f, 34f)]
        [TestCase("spread", 1024, 768, "ThreeCardButton/Title", 406.391f, 481.266f, 211.219f, 27.5f)]
        public void StaticElementsMatchSettledReferenceRectangles(string stage, int width, int height,
            string key, float x, float y, float w, float h)
        {
            var actual = Read<Rect>(Compute(stage, width, height)[key], "Rect");
            Assert.That(actual.x, Is.EqualTo(x).Within(0.4f));
            Assert.That(actual.y, Is.EqualTo(y).Within(0.4f));
            Assert.That(actual.width, Is.EqualTo(w).Within(0.4f));
            Assert.That(actual.height, Is.EqualTo(h).Within(0.4f));
        }

        [TestCase("cover", 1280, 720)]
        [TestCase("cover", 1024, 768)]
        [TestCase("spread", 1280, 720)]
        [TestCase("spread", 1024, 768)]
        [TestCase("question", 1280, 720)]
        [TestCase("question", 1024, 768)]
        public void RenderingDensityScalesEveryRectangleAndFontButNotTracking(string stage, int width, int height)
        {
            var a = Compute(stage, width, height);
            var b = Compute(stage, width * 2, height * 2);
            foreach (DictionaryEntry item in a)
            {
                var x = Read<Rect>(item.Value, "Rect");
                var y = Read<Rect>(b[item.Key], "Rect");
                Assert.That(Vector2.Distance(x.position * 2f, y.position), Is.LessThan(0.1f), item.Key.ToString());
                Assert.That(Vector2.Distance(x.size * 2f, y.size), Is.LessThan(0.1f), item.Key.ToString());
                Assert.That(Read<float>(b[item.Key], "FontSize"), Is.EqualTo(Read<float>(item.Value, "FontSize") * 2f).Within(0.01f));
                Assert.That(Read<float>(b[item.Key], "Tracking"), Is.EqualTo(Read<float>(item.Value, "Tracking")));
            }
        }

        [Test]
        public void CoverUsesTheApprovedTiltAndCenteredOrnaments()
        {
            foreach (var size in new[] { new Vector2(1280, 720), new Vector2(1024, 768) })
            {
                var frame = Compute("cover", size.x, size.y);
                Assert.That(Read<float>(frame["TitleText"], "Rotation"), Is.EqualTo(2f),
                    "CSS -2 degrees maps to +2 around Unity's upward Y axis.");
                foreach (var key in new[] { "RitualCoverSeal", "RitualTitleRule", "RitualCoverCaption", "StartReadingButton", "QuitButton" })
                    Assert.That(Read<Rect>(frame[key], "Rect").center.x, Is.EqualTo(size.x / 2f).Within(0.1f));
            }
        }

        private static IDictionary Compute(string stage, float width, float height)
        {
            var type = typeof(RitualReadingView).Assembly.GetType("TarotUnity.UI.RitualStaticLayout");
            Assert.That(type, Is.Not.Null, "Static stages need measured reference geometry, not approximate placements.");
            return (IDictionary)type.GetMethod("Compute", BindingFlags.Public | BindingFlags.Static)
                .Invoke(null, new object[] { stage, width, height });
        }

        private static T Read<T>(object element, string key) => (T)element.GetType().GetField(key).GetValue(element);
    }
}
