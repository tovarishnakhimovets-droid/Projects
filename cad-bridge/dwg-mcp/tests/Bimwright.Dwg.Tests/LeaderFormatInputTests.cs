using Bimwright.Dwg.Plugin.Annotation;
using Newtonsoft.Json.Linq;
using Xunit;

namespace Bimwright.Dwg.Tests
{
    public sealed class LeaderFormatInputTests
    {
        [Fact]
        public void Underline_removal_preserves_escaped_backslashes_nested_fields_and_other_formatting()
        {
            const string input = @"{\C150;\LКран\l}{\\L}{\S\L/x\l;}\P\L%<\AcExpr %<\AcX \L \l>% \l>%\l";
            const string expected = @"{\C150;Кран}{\\L}{\S\L/x\l;}\P%<\AcExpr %<\AcX \L \l>% \l>%";
            Assert.Equal(expected, LeaderFormatOptions.StripUnderline(input));
        }

        [Fact]
        public void Text_only_request_keeps_exact_MText_and_defaults_to_preview()
        {
            var request = Request(new JObject { ["contents"] = @"{\C1;НК2}\P{\Lстрока\l}", ["height"] = 2.5 });
            Assert.True(LeaderFormatRequest.TryParse(request, out var input, out var error), error);
            Assert.True(input.DryRun);
            var change = Assert.Single(input.Changes);
            Assert.Equal("1A", change.Handle);
            Assert.Null(change.Format);
            Assert.Equal(@"{\C1;НК2}\P{\Lстрока\l}", change.TextFormat.contents);
            Assert.Equal(2.5, change.TextFormat.height);
            Assert.Equal(new[] { 1.0, 2.0, 0.0 }, Assert.Single(change.Expected.arrow_points));
            Assert.True(change.Expected.Matches(change.Expected));
        }

        [Theory]
        [InlineData("{'contents': '%<field>%'}", "fields")]
        [InlineData("{'underline': null}", "underline")]
        [InlineData("{'color_index': 1, 'color_rgb': [255, 0, 0]}", "cannot be combined")]
        [InlineData("{'find_text': 'НК2', 'width': 5}", "whole text")]
        [InlineData("{'line_spacing_factor': 4.1}", "line_spacing_factor")]
        public void Text_format_refuses_invalid_or_ambiguous_values(string textFormat, string errorText)
        {
            var request = Request(JObject.Parse(textFormat));
            Assert.False(LeaderFormatRequest.TryParse(request, out _, out var error));
            Assert.Contains(errorText, error);
        }

        [Fact]
        public void Typed_serialization_keeps_false_but_omits_unspecified_fields()
        {
            var request = new JObject { ["underline"] = false, ["find_text"] = "НК2" };
            Assert.True(LeaderTextFormatOptions.TryParse(request, out var parsed, out var error), error);
            Assert.True(JToken.DeepEquals(request, parsed.ToJObject()));
        }

        private static JObject Request(JObject textFormat) => new JObject
        {
            ["expected_document"] = @"C:\Проекты\План.dwg",
            ["expected_fingerprint"] = "b606d2f2-e2aa-4141-bbc1-28d87a3d648f",
            ["changes"] = new JArray
            {
                new JObject
                {
                    ["handle"] = "001a",
                    ["expected"] = new JObject
                    {
                        ["landing_enabled"] = true, ["dogleg_enabled"] = true, ["landing_length"] = 2,
                        ["left_attachment"] = "AttachmentMiddle", ["right_attachment"] = "AttachmentMiddle",
                        ["text"] = @"\LНК2\l",
                        ["arrow_points"] = new JArray { new JArray(1, 2, 0) },
                        ["dogleg_lengths"] = new JArray(2),
                        ["text_style_handle"] = "11", ["text_color"] = "ByLayer",
                        ["text_height"] = 2.5, ["text_width"] = 0, ["line_spacing_factor"] = 1
                    },
                    ["text_format"] = textFormat
                }
            }
        };
    }
}
