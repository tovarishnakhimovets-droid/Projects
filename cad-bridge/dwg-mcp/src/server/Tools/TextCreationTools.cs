using System.ComponentModel;
using System.Text.Json.Serialization;
using System.Threading.Tasks;
using Bimwright.Dwg.Plugin.Annotation;
using ModelContextProtocol.Server;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Bimwright.Dwg.Server.Tools
{
    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    public sealed class LeaderFormatOptionsArguments
    {
        [Description("Enable or disable the horizontal landing.")]
        public bool? landing_enabled { get; set; }
        [Description("Positive landing length in WCS drawing units.")]
        public double? landing_length { get; set; }
        [Description("Left text attachment: top_of_first_line, middle_of_first_line, middle, middle_of_last_line, bottom_of_last_line, bottom_of_first_line.")]
        public string left_attachment { get; set; }
        [Description("Right text attachment; same choices as left_attachment.")]
        public string right_attachment { get; set; }
        [Description("Enable or disable native text underlining at the attachment.")]
        public bool? underline { get; set; }

        internal JObject ToJObject() => JObject.FromObject(this, JsonSerializer.Create(
            new JsonSerializerSettings { NullValueHandling = NullValueHandling.Ignore }));
    }

    [McpServerToolType]
    public class TextCreationTools
    {
        [McpServerTool(Name = "dwg_create_leader", ReadOnly = false, Idempotent = false), Description(
            "Create one non-annotative MLeader with a straight segment and closed-filled arrow. " +
            "By default it has no landing, dogleg or text frame. Optional format sets the landing, " +
            "text attachment and underline; optional text_format sets MText content and appearance. " +
            "The first WCS point fixes the arrow tip. The second " +
            "places the text anchor; AutoCAD may recalculate the leader terminal when formatting. " +
            "Available in drawing and annotation profiles.")]
        public static Task<string> CreateLeader(
            [Description("JSON array of two WCS points: arrow tip, then text anchor; x/y required, z defaults to 0.")] string points,
            [Description("Optional MText annotation; omit for an arrow without text.")] string text = null,
            [Description("Optional target layer; missing layer is created transactionally.")] string layer = null,
            [Description("ACI index 1-256; default 256 is ByLayer.")] int? color_index = null,
            [Description("Finite positive text height; default 2.5 drawing units.")] double? height = null,
            [Description("Finite positive arrow size; default 2.5 drawing units.")] double? arrow_size = null,
            [Description("Optional existing local horizontal non-annotative text style.")] string text_style = null,
            [Description("Optional format overrides. Attachment and underline require non-empty MText.")] LeaderFormatOptionsArguments format = null,
            [Description("Optional MText formatting. Its height and text_style override the base values. Supply contents here or via text, never both.")] LeaderTextFormatOptions text_format = null)
        {
            if (!TryBuildLeaderRequest(points, text, layer, color_index, height, arrow_size,
                text_style, out var request, out var error, format, text_format))
                return Task.FromResult(JsonConvert.SerializeObject(new { ok = false, error }));
            return ToolGateway.LoggedCall("create_leader", request, request);
        }

        internal static bool TryBuildLeaderRequest(string points, string text, string layer,
            int? colorIndex, double? height, double? arrowSize, string textStyle,
            out JObject request, out string error, LeaderFormatOptionsArguments format = null,
            LeaderTextFormatOptions textFormat = null)
        {
            request = null;
            JArray vertices;
            try { vertices = JArray.Parse(points ?? ""); }
            catch (JsonException) { error = "points must be a JSON array of exactly two WCS points"; return false; }
            var candidate = new JObject { ["points"] = vertices, ["color_index"] = colorIndex ?? 256 };
            if (text != null) candidate["text"] = text;
            if (layer != null) candidate["layer"] = layer;
            if (height.HasValue) candidate["height"] = height.Value;
            if (arrowSize.HasValue) candidate["arrow_size"] = arrowSize.Value;
            if (textStyle != null) candidate["text_style"] = textStyle;
            if (format != null) candidate["format"] = format.ToJObject();
            if (textFormat != null) candidate["text_format"] = textFormat.ToJObject();
            if (!AnnotationRequestValidation.TryReadLeader(candidate, out _, out error)) return false;
            request = candidate;
            return true;
        }

        [McpServerTool(Name = "dwg_create_mtext", ReadOnly = false, Idempotent = false), Description(
            "Create one editable multiline MText in the current drawing space. location is a JSON WCS point " +
            "in drawing units; height defaults to 2.5 and rotation is in degrees. Optional text_style must " +
            "be an existing local horizontal non-annotative style. Width is non-negative; zero or omission " +
            "disables automatic word wrap. Text retains native MText formatting. Color defaults to ByLayer. " +
            "Does not change the current text style or save the drawing.")]
        public static Task<string> CreateMText(
            [Description("Non-empty multiline text or native MText formatted contents.")] string text,
            [Description("JSON WCS point object, e.g. {\"x\":0,\"y\":0,\"z\":0}.")] string location,
            [Description("Finite non-negative wrapping width in drawing units; default 0 (no wrap).")] double? width = null,
            [Description("Finite positive text height in drawing units; default 2.5.")] double? height = null,
            [Description("Finite rotation in degrees; default 0.")] double? rotation = null,
            [Description("Optional layer name; a missing layer is created in the same transaction.")] string layer = null,
            [Description("ACI index 1-256; default 256 means ByLayer.")] int? color_index = null,
            [Description("Optional existing local horizontal non-annotative text style name.")] string text_style = null)
        {
            if (!TryBuildMTextRequest(text, location, width, height, rotation, layer, color_index,
                text_style, out var request, out var error))
                return Task.FromResult(JsonConvert.SerializeObject(new { ok = false, error }));
            return ToolGateway.LoggedCall("create_mtext", request, request);
        }

        internal static bool TryBuildMTextRequest(string text, string location, double? width,
            double? height, double? rotation, string layer, int? colorIndex, string textStyle,
            out JObject request, out string error)
        {
            request = null;
            error = null;
            JObject point;
            try { point = JObject.Parse(location ?? ""); }
            catch (JsonException)
            {
                error = "location must be a JSON point object with numeric x and y fields";
                return false;
            }
            var candidate = new JObject
            {
                ["text"] = text, ["location"] = point, ["color_index"] = colorIndex ?? 256
            };
            if (width.HasValue) candidate["width"] = width.Value;
            if (height.HasValue) candidate["height"] = height.Value;
            if (rotation.HasValue) candidate["rotation"] = rotation.Value;
            if (layer != null) candidate["layer"] = layer;
            if (textStyle != null) candidate["text_style"] = textStyle;
            if (!AnnotationRequestValidation.TryReadMText(candidate, out _, out error)) return false;
            request = candidate;
            return true;
        }

        [McpServerTool(Name = "dwg_create_text", ReadOnly = false, Idempotent = false), Description(
            "Create one single-line DBText in the current AutoCAD space. position is a JSON point " +
            "object with finite numeric x, y, and optional z, in WCS drawing units. Height defaults " +
            "to 2.5 and rotation is in degrees. text_style must already exist; this tool does not " +
            "create or modify styles or change the current text style. Optional width_factor is " +
            "an entity override. Color defaults to explicit ByLayer (ACI 256). Does not save.")]
        public static Task<string> CreateText(
            [Description("Non-empty single-line text content.")] string text,
            [Description("JSON WCS point object, e.g. {\"x\":0,\"y\":0,\"z\":0}.")] string position,
            [Description("Optional finite positive text height in drawing units; default 2.5.")] double? height = null,
            [Description("Optional finite text rotation in degrees; default 0.")] double? rotation = null,
            [Description("Optional target layer name; existing creation semantics are retained.")] string layer = null,
            [Description("ACI index 1-256. Omit or use 256 for ByLayer.")] int? color_index = null,
            [Description("Optional existing local horizontal non-annotative text style name.")] string text_style = null,
            [Description("Optional finite positive entity width factor.")] double? width_factor = null)
        {
            if (!TryBuildRequest(text, position, height, rotation, layer, color_index,
                text_style, width_factor, out var request, out var error))
                return Task.FromResult(JsonConvert.SerializeObject(new { ok = false, error }));
            return ToolGateway.LoggedCall("create_text", request, request);
        }

        internal static bool TryBuildRequest(string text, string position, double? height,
            double? rotation, string layer, int? colorIndex, string textStyle, double? widthFactor,
            out JObject request, out string error)
        {
            request = null;
            error = null;
            JObject point;
            try { point = JObject.Parse(position ?? ""); }
            catch (JsonException)
            {
                error = "position must be a JSON point object with numeric x and y fields";
                return false;
            }
            var candidate = new JObject
            {
                ["text"] = text,
                ["position"] = point,
                ["color_index"] = colorIndex ?? 256
            };
            if (height.HasValue) candidate["height"] = height.Value;
            if (rotation.HasValue) candidate["rotation"] = rotation.Value;
            if (layer != null) candidate["layer"] = layer;
            if (textStyle != null) candidate["text_style"] = textStyle;
            if (widthFactor.HasValue) candidate["width_factor"] = widthFactor.Value;
            if (!AnnotationRequestValidation.TryReadDbText(candidate, out _, out error)) return false;
            request = candidate;
            return true;
        }
    }
}
