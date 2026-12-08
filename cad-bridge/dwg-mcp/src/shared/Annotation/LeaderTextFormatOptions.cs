using System;
using System.Linq;
using System.Text.Json.Serialization;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Bimwright.Dwg.Plugin.Annotation
{
    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    public sealed class LeaderTextFormatOptions
    {
        public string contents { get; set; }
        public string text_style { get; set; }
        public string font { get; set; }
        public int? color_index { get; set; }
        public int[] color_rgb { get; set; }
        public double? height { get; set; }
        public double? width { get; set; }
        public double? width_factor { get; set; }
        public double? tracking_factor { get; set; }
        public double? oblique_degrees { get; set; }
        public bool? bold { get; set; }
        public bool? italic { get; set; }
        public bool? underline { get; set; }
        public bool? overline { get; set; }
        public bool? strikethrough { get; set; }
        public string script { get; set; }
        public string letter_case { get; set; }
        public string stack { get; set; }
        public string alignment { get; set; }
        public double? line_spacing_factor { get; set; }
        public string clear_formatting { get; set; }
        public string find_text { get; set; }

        public static bool TryParse(JToken token, out LeaderTextFormatOptions options, out string error)
            => LeaderFormatJson.TryParse(() => Parse(token), out options, out error);

        internal JObject ToJObject() => JObject.FromObject(this, JsonSerializer.Create(
            new JsonSerializerSettings { NullValueHandling = NullValueHandling.Ignore }));

        private static LeaderTextFormatOptions Parse(JToken token)
        {
            var value = LeaderFormatJson.Object(token, "text_format", "contents", "text_style", "font", "color_index",
                "color_rgb", "height", "width", "width_factor", "tracking_factor", "oblique_degrees", "bold",
                "italic", "underline", "overline", "strikethrough", "script", "letter_case", "stack", "alignment",
                "line_spacing_factor", "clear_formatting", "find_text");
            if (!value.Properties().Any(property => property.Name != "find_text"))
                throw new ArgumentException("text_format must contain at least one requested change");

            var format = new LeaderTextFormatOptions
            {
                contents = OptionalText(value, "contents", LeaderFormatJson.MaximumText, true),
                text_style = OptionalName(value, "text_style"),
                font = OptionalName(value, "font"),
                color_index = value["color_index"] == null ? (int?)null : ReadInteger(value["color_index"], "color_index", 0, 256),
                color_rgb = value["color_rgb"] == null ? null : LeaderFormatJson.Array(value["color_rgb"], "color_rgb", 3, 3)
                    .Select(component => ReadInteger(component, "color_rgb component", 0, 255)).ToArray(),
                height = LeaderFormatJson.OptionalNumber(value, "height", 0, LeaderFormatJson.MaximumDistance, false),
                width = LeaderFormatJson.OptionalNumber(value, "width", 0, LeaderFormatJson.MaximumDistance),
                width_factor = LeaderFormatJson.OptionalNumber(value, "width_factor", 0, 100, false),
                tracking_factor = LeaderFormatJson.OptionalNumber(value, "tracking_factor", 0, 100, false),
                oblique_degrees = LeaderFormatJson.OptionalNumber(value, "oblique_degrees", -85, 85),
                bold = LeaderFormatJson.OptionalBool(value, "bold"),
                italic = LeaderFormatJson.OptionalBool(value, "italic"),
                underline = LeaderFormatJson.OptionalBool(value, "underline"),
                overline = LeaderFormatJson.OptionalBool(value, "overline"),
                strikethrough = LeaderFormatJson.OptionalBool(value, "strikethrough"),
                script = LeaderFormatJson.OptionalChoice(value, "script", "normal", "superscript", "subscript"),
                letter_case = LeaderFormatJson.OptionalChoice(value, "letter_case", "upper", "lower"),
                stack = LeaderFormatJson.OptionalChoice(value, "stack", "stack", "unstack"),
                alignment = LeaderFormatJson.OptionalChoice(value, "alignment", "left", "center", "right", "justify", "distributed"),
                line_spacing_factor = LeaderFormatJson.OptionalNumber(value, "line_spacing_factor", 0.25, 4),
                clear_formatting = LeaderFormatJson.OptionalChoice(value, "clear_formatting", "all", "character", "paragraph"),
                find_text = OptionalText(value, "find_text", LeaderFormatJson.MaximumText)
            };
            if (format.color_index.HasValue && format.color_rgb != null)
                throw new ArgumentException("color_index and color_rgb cannot be combined");
            if (format.contents?.Contains("%<") == true)
                throw new ArgumentException("contents must not contain fields");
            if (format.font != null && format.font.IndexOfAny(new[] { '\\', '|', ';', '{', '}' }) >= 0)
                throw new ArgumentException("font must be a typeface name without MTEXT formatting delimiters");
            if (format.find_text != null &&
                (format.contents != null || format.text_style != null || format.width.HasValue || format.line_spacing_factor.HasValue))
                throw new ArgumentException("contents, text_style, width and line_spacing_factor apply to the whole text");
            return format;
        }

        private static string OptionalText(JObject value, string field, int maximum, bool allowEmpty = false)
            => value[field] == null ? null : LeaderFormatJson.String(value[field], field, maximum, allowEmpty);

        private static string OptionalName(JObject value, string field)
        {
            var name = OptionalText(value, field, 255);
            if (name?.Any(char.IsControl) == true)
                throw new ArgumentException(field + " must not contain control characters");
            return name;
        }

        private static int ReadInteger(JToken token, string field, int minimum, int maximum)
        {
            if (token?.Type != JTokenType.Integer) throw new ArgumentException(field + " must be an integer");
            return (int)LeaderFormatJson.Number(token, field, minimum, maximum);
        }
    }
}
