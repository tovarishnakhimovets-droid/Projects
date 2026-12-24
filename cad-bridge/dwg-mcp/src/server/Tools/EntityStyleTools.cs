// Modified by the CAD team (2026-10-09): text/style tools; see cad-bridge/docs/TOOLS.md#text.
using System;
using System.ComponentModel;
using System.Linq;
using System.Threading.Tasks;
using Bimwright.Dwg.Plugin.Cad;
using ModelContextProtocol.Server;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Bimwright.Dwg.Server.Tools
{
    [McpServerToolType]
    public class EntityStyleTools
    {
        [McpServerTool(Name = "dwg_set_lineweight", ReadOnly = false, Idempotent = true), Description(
            "Set lineweight for 1-1000 entities identified by handles. " +
            "mode is explicit (requires lineweight_mm), by_layer, or by_block. " +
            "Millimeters must be an exact supported AutoCAD lineweight, e.g. 0.30. " +
            "All targets are checked before writing; the whole request is one transaction. " +
            "Does not change LWDISPLAY or save the drawing.")]
        public static Task<string> SetLineweight(
            [Description("Array of unique AutoCAD hexadecimal handles.")] string[] handles,
            [Description("Lineweight in millimeters, required only for mode=explicit.")] double? lineweight_mm = null,
            [Description("explicit, by_layer, or by_block.")] string mode = "explicit")
        {
            if (!ValidateNames(handles, "handles", out var error)) return InputError(error);
            var weight = lineweight_mm.HasValue ? new JValue(lineweight_mm.Value) : null;
            if (!LineweightSpec.TryParse(weight, mode, out _, out error)) return InputError(error);
            var request = new JObject { ["handles"] = new JArray(handles), ["mode"] = mode };
            if (weight != null) request["lineweight_mm"] = weight;
            return ToolGateway.LoggedCall("set_lineweight", request, request);
        }

        [McpServerTool(Name = "dwg_set_layer_lineweight", ReadOnly = false, Idempotent = true), Description(
            "Set the explicit lineweight of 1-1000 existing layers in millimeters. " +
            "For example 0.30 sets 0.30 mm. Entities using ByLayer inherit this value. " +
            "Locked, dependent, missing, or unwritable targets refuse the whole request. " +
            "All changes use one transaction; does not change LWDISPLAY or save.")]
        public static Task<string> SetLayerLineweight(
            [Description("Array of unique existing layer names.")] string[] layers,
            [Description("An exact supported AutoCAD lineweight in millimeters, e.g. 0.30.")] double lineweight_mm)
        {
            if (!ValidateNames(layers, "layers", out var error)) return InputError(error);
            if (!LineweightSpec.TryParse(new JValue(lineweight_mm), "explicit", out _, out error))
                return InputError(error);
            var request = new JObject
            {
                ["layers"] = new JArray(layers),
                ["lineweight_mm"] = lineweight_mm
            };
            return ToolGateway.LoggedCall("set_layer_lineweight", request, request);
        }

        [McpServerTool(Name = "dwg_create_hatch", ReadOnly = false, Idempotent = false), Description(
            "Create one native SOLID or predefined pattern Hatch in a Circle or closed lightweight Polyline. " +
            "One loop, no holes. For patterns supply expected_document and expected_fingerprint from drawing info. " +
            "Guarded calls preview by default. Apply with dry_run=false. Legacy unguarded SOLID writes directly. " +
            "Layer must exist, defaults to boundary layer. " +
            "Use either ACI color_index or true color_rgb [r,g,b], or omit both for ByLayer. " +
            "above_entities places the fill above existing entities and the boundary above " +
            "the fill; below_entities puts the fill at the bottom. Returns the hatch handle. " +
            "Validates before writing and creates the hatch in one transaction. Does not save.")]
        public static Task<string> CreateHatch(
            [Description("Handle of one Circle or closed lightweight Polyline in the current space.")] string boundary_handle,
            [Description("Optional existing target layer; defaults to the boundary layer.")] string layer = null,
            [Description("Optional ACI index 1-256 (256 means ByLayer). Cannot be combined with color_rgb.")] int? color_index = null,
            [Description("Optional true color [r,g,b], exactly three integers 0-255. White: [255,255,255].")] int[] color_rgb = null,
            [Description("Associate the hatch with its boundary.")] bool associative = true,
            [Description("above_entities or below_entities.")] string draw_order = "above_entities",
            [Description("Existing predefined name, e.g. ANSI31, BRICK, AR-B816, EARTH. Default SOLID.")] string pattern_name = null,
            [Description("Pattern scale 1e-8 to 1e8, default 1.")] double? pattern_scale = null,
            [Description("Rotation relative to the pattern in degrees (-360..360), default 0.")] double? angle_degrees = null,
            [Description("Pattern origin [x,y] in the boundary plane, WCS XY for +Z.")] double[] origin = null,
            [Description("Exact active document_path.")] string expected_document = null,
            [Description("Active drawing fingerprint GUID.")] string expected_fingerprint = null,
            [Description("Preview without committing. Requires document identity.")] bool? dry_run = null)
        {
            var request = new JObject
            {
                ["boundary_handle"] = boundary_handle,
                ["associative"] = associative,
                ["draw_order"] = draw_order
            };
            if (layer != null) request["layer"] = layer;
            if (color_index.HasValue) request["color_index"] = color_index.Value;
            if (color_rgb != null) request["color_rgb"] = new JArray(color_rgb);
            if (pattern_name != null) request["pattern_name"] = pattern_name;
            if (pattern_scale.HasValue) request["pattern_scale"] = pattern_scale.Value;
            if (angle_degrees.HasValue) request["angle_degrees"] = angle_degrees.Value;
            if (origin != null) request["origin"] = new JArray(origin);
            if (expected_document != null) request["expected_document"] = expected_document;
            if (expected_fingerprint != null) request["expected_fingerprint"] = expected_fingerprint;
            if (dry_run.HasValue) request["dry_run"] = dry_run.Value;
            if (!CreateHatchInput.TryParse(request, out _, out var error)) return InputError(error);
            return ToolGateway.LoggedCall("create_hatch", request, request);
        }

        [McpServerTool(Name = "dwg_set_text_style", ReadOnly = false, Idempotent = true), Description(
            "Assign an existing non-annotative text_style to 1-1000 plain DBText or MText handles. " +
            "Preserves contents, explicit height/width, justification reference anchor and current defaults. " +
            "AutoCAD may recompute derived text bounds/insertion for non-default justification. " +
            "MText inline font overrides are preserved. Attributes, aligned/fit/annotative text, locked/xref targets " +
            "and missing styles refuse the whole transaction. Does not save.")]
        public static Task<string> SetTextStyle(
            [Description("Array of unique non-zero hexadecimal entity handles.")] string[] handles,
            [Description("Name of an existing non-annotative text style; its definition is not changed.")] string text_style)
        {
            var request = new JObject { ["handles"] = handles == null ? null : new JArray(handles), ["text_style"] = text_style };
            if (!PropertyStyleInput.TrySet(request, out _, out _, out var error)) return InputError(error);
            return ToolGateway.LoggedCall("set_text_style", request, request);
        }

        [McpServerTool(Name = "dwg_match_properties", ReadOnly = false, Idempotent = true), Description(
            "Copy only properties explicitly listed from one existing unlocked source to 1-1000 targets. " +
            "Allowed: layer,color,linetype,linetype_scale,lineweight,text_style,height,width_factor,oblique. " +
            "Copies raw ByLayer/ByBlock/RGB values; no effective layer-value conversion. Text properties " +
            "require non-annotative plain DBText/MText; width_factor and oblique require DBText. " +
            "Contents, position, rotation, alignment and style definitions are never copied; aligned/fit text is refused. " +
            "All targets are checked before writing and use one transaction. Failures before Commit are not committed; " +
            "after Commit errors or connection loss, inspect actual state before retrying. Does not save.")]
        public static Task<string> MatchProperties(
            [Description("Handle of the existing unlocked source entity.")] string source_handle,
            [Description("Array of unique target handles, excluding the source.")] string[] target_handles,
            [Description("Explicit non-empty list of supported property names; no all option.")] string[] properties)
        {
            var request = new JObject { ["source_handle"] = source_handle,
                ["target_handles"] = target_handles == null ? null : new JArray(target_handles),
                ["properties"] = properties == null ? null : new JArray(properties) };
            if (!PropertyStyleInput.TryMatch(request, out _, out _, out _, out var error)) return InputError(error);
            return ToolGateway.LoggedCall("match_properties", request, request);
        }

        private static bool ValidateNames(string[] names, string field, out string error)
        {
            error = null;
            if (names == null || names.Length == 0 || names.Length > 1000 ||
                names.Any(string.IsNullOrWhiteSpace))
            {
                error = field + " must contain 1-1000 non-empty strings";
                return false;
            }
            if (names.Distinct(StringComparer.OrdinalIgnoreCase).Count() != names.Length)
            {
                error = field + " must not contain duplicates";
                return false;
            }
            return true;
        }

        private static Task<string> InputError(string error)
            => Task.FromResult(JsonConvert.SerializeObject(new { ok = false, error }));
    }
}
