using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.Json.Serialization;
using Bimwright.Dwg.Plugin.Cad;
using Bimwright.Dwg.Plugin.Drawing;
using Newtonsoft.Json.Linq;

namespace Bimwright.Dwg.Plugin.Annotation
{
    public sealed class LeaderFormatOptions
    {
        private static readonly string[] Attachments =
        {
            "top_of_first_line", "middle_of_first_line", "middle", "middle_of_last_line",
            "bottom_of_last_line", "bottom_of_first_line"
        };

        private LeaderFormatOptions(JObject value)
        {
            LandingEnabled = LeaderFormatJson.OptionalBool(value, "landing_enabled");
            LandingLength = LeaderFormatJson.OptionalNumber(value, "landing_length", 0, LeaderFormatJson.MaximumDistance, false);
            LeftAttachment = LeaderFormatJson.OptionalChoice(value, "left_attachment", Attachments);
            RightAttachment = LeaderFormatJson.OptionalChoice(value, "right_attachment", Attachments);
            Underline = LeaderFormatJson.OptionalBool(value, "underline");
        }

        public bool? LandingEnabled { get; }
        public double? LandingLength { get; }
        public string LeftAttachment { get; }
        public string RightAttachment { get; }
        public bool? Underline { get; }
        public bool RequiresText => LeftAttachment != null || RightAttachment != null || Underline.HasValue;

        public static bool TryParse(JToken token, out LeaderFormatOptions options, out string error)
            => LeaderFormatJson.TryParse(() =>
            {
                var value = LeaderFormatJson.Object(token, "format", "landing_enabled", "landing_length",
                    "left_attachment", "right_attachment", "underline");
                if (!value.HasValues) throw new ArgumentException("format must contain at least one requested change");
                return new LeaderFormatOptions(value);
            }, out options, out error);

        public static string StripUnderline(string contents)
        {
            if (string.IsNullOrEmpty(contents)) return contents;
            var result = new StringBuilder(contents.Length);
            int fieldDepth = 0;
            bool inArgument = false;
            for (int i = 0; i < contents.Length; i++)
            {
                char ch = contents[i];
                if (i + 1 == contents.Length)
                {
                    result.Append(ch);
                    break;
                }

                char next = contents[i + 1];
                if (ch == '\\')
                {
                    // Copy escaped characters together. Field expressions and
                    // argument strings have their own escape semantics.
                    if (fieldDepth != 0 || inArgument || (next != 'L' && next != 'l'))
                        result.Append(ch).Append(next);
                    if (fieldDepth == 0 && !inArgument &&
                        (next == 'f' || next == 'F' || next == 'p' || next == 'S'))
                        inArgument = true;
                    i++;
                    continue;
                }
                if (!inArgument && ch == '%' && next == '<')
                {
                    fieldDepth++;
                    result.Append(ch).Append(next);
                    i++;
                    continue;
                }
                if (fieldDepth > 0 && ch == '>' && next == '%')
                {
                    fieldDepth--;
                    result.Append(ch).Append(next);
                    i++;
                    continue;
                }
                if (inArgument && ch == ';') inArgument = false;
                result.Append(ch);
            }
            return result.ToString();
        }
    }

    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    public sealed class LeaderFormatSnapshot
    {
        [JsonRequired] public bool landing_enabled { get; set; }
        [JsonRequired] public bool dogleg_enabled { get; set; }
        [JsonRequired] public double landing_length { get; set; }
        [JsonRequired] public string left_attachment { get; set; }
        [JsonRequired] public string right_attachment { get; set; }
        [JsonRequired] public string text { get; set; }
        [JsonRequired] public double[][] arrow_points { get; set; }
        [JsonRequired] public double[] dogleg_lengths { get; set; }
        [JsonRequired] public string text_style_handle { get; set; }
        [JsonRequired] public string text_color { get; set; }
        [JsonRequired] public double text_height { get; set; }
        [JsonRequired] public double text_width { get; set; }
        [JsonRequired] public double line_spacing_factor { get; set; }

        internal bool Matches(LeaderFormatSnapshot other) => other != null &&
            landing_enabled == other.landing_enabled && dogleg_enabled == other.dogleg_enabled &&
            landing_length == other.landing_length && left_attachment == other.left_attachment &&
            right_attachment == other.right_attachment && text == other.text &&
            text_style_handle == other.text_style_handle && text_color == other.text_color &&
            text_height == other.text_height && text_width == other.text_width &&
            line_spacing_factor == other.line_spacing_factor &&
            arrow_points != null && other.arrow_points != null &&
            dogleg_lengths != null && other.dogleg_lengths != null &&
            arrow_points.Length == other.arrow_points.Length &&
            arrow_points.Zip(other.arrow_points, (left, right) => left.SequenceEqual(right)).All(equal => equal) &&
            dogleg_lengths.SequenceEqual(other.dogleg_lengths);
    }

    public sealed class LeaderFormatChange
    {
        internal LeaderFormatChange(string handle, LeaderFormatSnapshot expected, LeaderFormatOptions format,
            LeaderTextFormatOptions textFormat)
        {
            Handle = handle;
            Expected = expected;
            Format = format;
            TextFormat = textFormat;
        }

        public string Handle { get; }
        public LeaderFormatSnapshot Expected { get; }
        public LeaderFormatOptions Format { get; }
        public LeaderTextFormatOptions TextFormat { get; }
    }

    // Shared validation for stdio and in-process requests that bypass stdio.
    public sealed class LeaderFormatRequest
    {
        public const int MaxLeaders = 100;
        public const int MaxArrows = 64;

        private LeaderFormatRequest(JObject request)
        {
            ExpectedDocument = LeaderFormatJson.String(request["expected_document"], "expected_document", 32767);
            if (DrawingIdentityPolicy.NormalizeDwgPath(ExpectedDocument) == null)
                throw new ArgumentException("expected_document must be a full DWG path");

            ExpectedFingerprint = LeaderFormatJson.String(request["expected_fingerprint"], "expected_fingerprint", 64);
            if (!Guid.TryParse(ExpectedFingerprint, out var guid) || guid == Guid.Empty)
                throw new ArgumentException("expected_fingerprint must be a nonempty GUID");

            DryRun = LeaderFormatJson.OptionalBool(request, "dry_run") ?? true;
            var changes = LeaderFormatJson.Array(request["changes"], "changes", 1, MaxLeaders);
            var handles = new HashSet<long>();
            var parsed = new List<LeaderFormatChange>(changes.Count);
            int characterCount = 0;
            foreach (var token in changes)
            {
                var item = LeaderFormatJson.Object(token, "change", "handle", "expected", "format", "text_format");
                var handle = LeaderFormatJson.String(item["handle"], "handle", 16);
                if (!CadWire.TryParseHandleValue(handle, out var value, out var error) || value <= 0)
                    throw new ArgumentException(error ?? "handle must be a positive hexadecimal handle");
                if (!handles.Add(value))
                    throw new ArgumentException("duplicate leader handle, including hexadecimal aliases");

                var expected = ReadSnapshot(item["expected"]);
                LeaderFormatOptions format = null;
                LeaderTextFormatOptions textFormat = null;
                if (item["format"] != null && !LeaderFormatOptions.TryParse(item["format"], out format, out error))
                    throw new ArgumentException(error);
                if (item["text_format"] != null && !LeaderTextFormatOptions.TryParse(item["text_format"], out textFormat, out error))
                    throw new ArgumentException(error);
                if (format == null && textFormat == null)
                    throw new ArgumentException("each change requires format or text_format");
                if (format?.Underline.HasValue == true && textFormat?.underline.HasValue == true)
                    throw new ArgumentException("request underline in format or text_format only once");

                characterCount += expected.text.Length + (textFormat?.contents?.Length ?? 0) +
                    (textFormat?.find_text?.Length ?? 0);
                if (characterCount > 200000) throw new ArgumentException("total text in changes exceeds 200000 characters");
                parsed.Add(new LeaderFormatChange(value.ToString("X", CultureInfo.InvariantCulture), expected, format, textFormat));
            }
            Changes = parsed.ToArray();
        }

        public string ExpectedDocument { get; }
        public string ExpectedFingerprint { get; }
        public bool DryRun { get; }
        public LeaderFormatChange[] Changes { get; }

        public static bool TryParse(JToken token, out LeaderFormatRequest result, out string error)
            => LeaderFormatJson.TryParse(() => new LeaderFormatRequest(LeaderFormatJson.Object(token, "params",
                "expected_document", "expected_fingerprint", "changes", "dry_run")), out result, out error);

        private static LeaderFormatSnapshot ReadSnapshot(JToken token)
        {
            var expected = LeaderFormatJson.Object(token, "expected", "landing_enabled", "dogleg_enabled",
                "landing_length", "left_attachment", "right_attachment", "text", "arrow_points", "dogleg_lengths",
                "text_style_handle", "text_color", "text_height", "text_width", "line_spacing_factor");
            var arrows = LeaderFormatJson.Array(expected["arrow_points"], "arrow_points", 1, MaxArrows);
            var lengths = LeaderFormatJson.Array(expected["dogleg_lengths"], "dogleg_lengths", 0, MaxArrows);
            return new LeaderFormatSnapshot
            {
                landing_enabled = LeaderFormatJson.Bool(expected["landing_enabled"], "landing_enabled"),
                dogleg_enabled = LeaderFormatJson.Bool(expected["dogleg_enabled"], "dogleg_enabled"),
                landing_length = LeaderFormatJson.Nonnegative(expected["landing_length"], "landing_length"),
                left_attachment = LeaderFormatJson.String(expected["left_attachment"], "left_attachment", 80),
                right_attachment = LeaderFormatJson.String(expected["right_attachment"], "right_attachment", 80),
                text = LeaderFormatJson.String(expected["text"], "text", LeaderFormatJson.MaximumText, true),
                arrow_points = arrows.Select(point => LeaderFormatJson.Array(point, "arrow_points entry", 3, 3)
                    .Select(coordinate => LeaderFormatJson.Number(coordinate, "arrow coordinate",
                        -LeaderFormatJson.MaximumDistance, LeaderFormatJson.MaximumDistance)).ToArray()).ToArray(),
                dogleg_lengths = lengths.Select(length => LeaderFormatJson.Nonnegative(length, "dogleg length")).ToArray(),
                text_style_handle = LeaderFormatJson.String(expected["text_style_handle"], "text_style_handle", 16, true),
                text_color = LeaderFormatJson.String(expected["text_color"], "text_color", 80, true),
                text_height = LeaderFormatJson.Nonnegative(expected["text_height"], "text_height"),
                text_width = LeaderFormatJson.Nonnegative(expected["text_width"], "text_width"),
                line_spacing_factor = LeaderFormatJson.Nonnegative(expected["line_spacing_factor"], "line_spacing_factor")
            };
        }
    }

    internal static class LeaderFormatJson
    {
        internal const double MaximumDistance = 1e12;
        internal const int MaximumText = 20000;

        internal static bool TryParse<T>(Func<T> parser, out T parsed, out string error) where T : class
        {
            parsed = null;
            error = null;
            try
            {
                parsed = parser();
                return true;
            }
            catch (Exception ex) when (ex is ArgumentException || ex is InvalidCastException ||
                ex is OverflowException || ex is FormatException)
            {
                error = ex.Message;
                return false;
            }
        }

        internal static JObject Object(JToken token, string field, params string[] fields)
        {
            var value = token as JObject ?? throw new ArgumentException(field + " must be an object");
            foreach (var property in value.Properties())
                if (!fields.Contains(property.Name))
                    throw new ArgumentException(field + " has an unknown field: " + property.Name);
            return value;
        }

        internal static JArray Array(JToken token, string field, int minimum, int maximum)
        {
            var value = token as JArray;
            if (value == null || value.Count < minimum || value.Count > maximum)
                throw new ArgumentException($"{field} must contain {minimum}..{maximum} entries");
            return value;
        }

        internal static string String(JToken token, string field, int maximum, bool allowEmpty = false)
        {
            var value = token?.Type == JTokenType.String ? token.Value<string>() : null;
            if (value == null || value.Length > maximum || value.IndexOf('\0') >= 0 ||
                (!allowEmpty && string.IsNullOrWhiteSpace(value)))
                throw new ArgumentException($"{field} must be a {(allowEmpty ? "" : "nonempty ")}string up to {maximum} characters without nulls");
            return value;
        }

        internal static string OptionalChoice(JObject value, string field, params string[] choices)
        {
            if (value[field] == null) return null;
            var name = String(value[field], field, 80);
            if (!choices.Contains(name))
                throw new ArgumentException(field + " must be one of: " + string.Join(", ", choices));
            return name;
        }

        internal static bool Bool(JToken token, string field)
        {
            if (token?.Type != JTokenType.Boolean) throw new ArgumentException(field + " must be boolean");
            return token.Value<bool>();
        }

        internal static bool? OptionalBool(JObject value, string field)
            => value[field] == null ? (bool?)null : Bool(value[field], field);

        internal static double Number(JToken token, string field, double min, double max, bool includeMin = true)
        {
            if (token?.Type != JTokenType.Integer && token?.Type != JTokenType.Float)
                throw new ArgumentException(field + " must be numeric");
            var value = token.Value<double>();
            if (double.IsNaN(value) || double.IsInfinity(value) || value < min || value > max ||
                (!includeMin && value == min))
                throw new ArgumentException(field + " is outside the supported numeric range");
            return value;
        }

        internal static double Nonnegative(JToken token, string field)
            => Number(token, field, 0, MaximumDistance);

        internal static double? OptionalNumber(JObject value, string field, double min, double max, bool includeMin = true)
            => value[field] == null ? (double?)null : Number(value[field], field, min, max, includeMin);
    }
}
