using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using NUnit.Framework;
using Shouldly;
using Svg.Converters;
using Svg.Converters.Svg;

namespace Svg.Tests.Win
{
    /// <summary>
    /// SVG numbers always use '.' - parsing and writing must not depend on the culture of the calling thread.
    /// </summary>
    [TestFixture]
    [SetCulture("de-DE")]
    public class GermanCultureParsingTests
    {
        [SetUp]
        public void SetUp()
        {
            SvgPlatform.Init();
        }

        [Test]
        public void RgbaAlpha_IsParsedInvariant()
        {
            var rect = ParseFirst<SvgRectangle>(@"<rect width=""10"" height=""10"" fill=""rgba(255, 0, 0, 0.5)"" />");

            var colour = ((SvgColourServer)rect.Fill).Colour;

            colour.A.ShouldBe((byte)127);
            colour.R.ShouldBe((byte)255);
        }

        [Test]
        public void RgbPercentages_AreParsedInvariant()
        {
            var rect = ParseFirst<SvgRectangle>(@"<rect width=""10"" height=""10"" fill=""rgb(50.2%, 0%, 100%)"" />");

            var colour = ((SvgColourServer)rect.Fill).Colour;

            colour.R.ShouldBe((byte)128);
            colour.G.ShouldBe((byte)0);
            colour.B.ShouldBe((byte)255);
        }

        [Test]
        public void ArcPathData_IsWrittenInvariant()
        {
            var segments = SvgPathBuilder.Parse("M0 0 A1.5 2.5 30.5 0 1 10.5 10.5");

            var d = new SvgPathBuilder().ConvertToString(segments);

            d.ShouldBe("M0 0 A1.5 2.5 30.5 0 1 10.5 10.5");
        }

        [Test]
        public void WritingAnElementDirectly_WritesNumbersInvariant()
        {
            var rect = new SvgRectangle { Width = 10, Height = 10, Opacity = 0.5f };

            string xml;
            using (var str = new StringWriter())
            {
                using (var writer = SvgEngine.Factory.CreateXmlTextWriter(str))
                    rect.Write(writer);
                xml = str.ToString();
            }

            xml.ShouldContain("opacity: 0.5;");
        }

        [Test]
        public void MarkerOrient_IsParsedAndWrittenInvariant()
        {
            var marker = ParseFirst<SvgMarker>(@"<marker orient=""45.5"" />");

            marker.Orient.Angle.ShouldBe(45.5f);
            marker.Orient.ToString().ShouldBe("45.5");
        }

        [Test]
        public void GradientStopOpacity_IsParsedInvariant()
        {
            var stop = new SvgGradientStop { Opacity = "0.5" };

            stop.GetOpacity().ShouldBe(0.5f);
        }

        [Test]
        public void GetXml_IsTheSameAsUnderTheInvariantCulture()
        {
            var doc = SvgDocument.FromSvg<SvgDocument>(SampleSvg);

            var german = doc.GetXML();
            string invariant;
            var oldCulture = CultureInfo.CurrentCulture;
            try
            {
                CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
                invariant = doc.GetXML();
            }
            finally
            {
                CultureInfo.CurrentCulture = oldCulture;
            }

            german.ShouldBe(invariant);
            german.ShouldNotContain("0,5");
        }

        [Test]
        public void RgbaInAStyleAttribute_IsParsedInvariant()
        {
            var rect = ParseFirst<SvgRectangle>(@"<rect width=""10"" height=""10"" style=""fill: rgba(255, 0, 0, 0.5)"" />");

            var colour = ((SvgColourServer)rect.Fill).Colour;

            colour.A.ShouldBe((byte)127);
            colour.R.ShouldBe((byte)255);
        }

        [Test]
        public void TextRotate_IsParsedInvariant()
        {
            var text = new SvgText { Rotate = "1.5 2.5" };

            var rotations = (List<float>)typeof(SvgTextBase).GetField("_rotations", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(text);

            rotations.ShouldBe(new[] { 1.5f, 2.5f });
        }

        [Test]
        [SetCulture("tr-TR")]
        public void EnumValues_AreLowerCasedInvariant()
        {
            new SvgFontStyleConverter().ConvertToString(SvgFontStyle.Italic).ShouldBe("italic");
        }

        [Test]
        [SetCulture("tr-TR")]
        public void UnitIdentifiers_AreLowerCasedInvariant()
        {
            var unit = (SvgUnit)SvgUnitConverterProvider.ConvertFromString("2IN");

            unit.Type.ShouldBe(SvgUnitType.Inch);
            unit.Value.ShouldBe(2f);
        }

        private static T ParseFirst<T>(string element) where T : SvgElement
        {
            var doc = SvgDocument.FromSvg<SvgDocument>($@"<svg width=""100"" height=""100"">{element}</svg>");
            return (T)doc.Children[0];
        }

        private const string SampleSvg = @"
<svg width=""200"" height=""100"" viewBox=""0 0 200.5 100.5"">
  <defs>
    <linearGradient id=""g""><stop offset=""0.5"" stop-opacity=""0.5"" stop-color=""red"" /></linearGradient>
    <marker id=""m"" orient=""45.5"" />
  </defs>
  <rect x=""1.5"" y=""2.5"" width=""50.25"" height=""20.75"" fill=""rgba(255, 0, 0, 0.5)"" opacity=""0.5"" />
  <path d=""M0 0 A1.5 2.5 30 0 1 10.5 10.5 L20.25 20.75"" fill-opacity=""0.25"" transform=""rotate(12.5)"" />
  <text x=""1.5"" y=""2.5"" font-size=""12.5"" font-style=""italic"">x</text>
</svg>";
    }
}
