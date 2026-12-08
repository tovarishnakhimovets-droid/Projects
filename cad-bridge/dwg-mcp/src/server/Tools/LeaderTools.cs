using System;
using System.ComponentModel;
using System.Threading.Tasks;
using Bimwright.Dwg.Plugin.Annotation;
using ModelContextProtocol.Server;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Required = System.Text.Json.Serialization.JsonRequiredAttribute;

namespace Bimwright.Dwg.Server.Tools
{
    public sealed class LeaderPositionChange
    {
        [Required] public string handle { get; set; }
        [Required] public int expected_leader_index { get; set; }
        [Required] public int expected_line_index { get; set; }
        [Required] public string expected_layer { get; set; }
        [Required] public string expected_owner_handle { get; set; }
        [Required, Description("Exact native MText.Contents, including all formatting escapes.")] public string expected_text { get; set; }
        [Required] public double[] expected_text_location { get; set; }
        [Required, Description("Exactly two complete WCS [x,y,z] vertices: arrow tip then terminal.")] public double[][] expected_vertices { get; set; }
        [Required] public double[] expected_dogleg { get; set; }
        [Required, Description("Exact native MLeader.TextLocation anchor [x,y,z], which may be the right text edge; not a bounding-box corner.")] public double[] new_text_location { get; set; }
        [Required, Description("Exact last leader vertex [x,y,z], consistent with the native text anchor, dogleg and landing; incompatible targets are refused.")] public double[] new_terminal { get; set; }
        [Required, Description("left or right: horizontal dogleg direction toward the text.")] public string dogleg_side { get; set; }
    }
    [McpServerToolType]
    public sealed class LeaderTools
    {
        [McpServerTool(Name = "dwg_set_leader_format", ReadOnly = false, Idempotent = false), Description(
            "Format 1–100 native MLeaders in the active saved DWG. Copy each exact format_snapshot from " +
            "dwg_get_entity_properties with geometry. Optional format sets landing and attachment. Optional text_format " +
            "edits whole MText or one unique visible fragment. Omit properties to retain them. Preview with dry_run " +
            "(default), then apply the same guarded batch in one transaction. Arrow points and line appearance are retained. No save.")]
        public static Task<string> SetLeaderFormat(string expected_document, string expected_fingerprint,
            LeaderFormatChangeArguments[] changes, bool dry_run = true)
        {
            if (ServerState.IsReadOnly) return Task.FromResult(ServerState.ReadOnlyError("dwg_set_leader_format"));
            var items = new JArray();
            if (changes != null)
                foreach (var change in changes)
                {
                    if (change == null) { items.Add(JValue.CreateNull()); continue; }
                    var item = new JObject { ["handle"] = change.handle,
                        ["expected"] = change.expected == null ? null : JObject.FromObject(change.expected) };
                    if (change.format != null) item["format"] = change.format.ToJObject();
                    if (change.text_format != null) item["text_format"] = change.text_format.ToJObject();
                    items.Add(item);
                }
            var request = new JObject
            {
                ["expected_document"] = expected_document,
                ["expected_fingerprint"] = expected_fingerprint,
                ["changes"] = items,
                ["dry_run"] = dry_run
            };
            if (!LeaderFormatRequest.TryParse(request, out var input, out var error))
                return Task.FromResult(JsonConvert.SerializeObject(new { ok = false, error }));
            return ToolGateway.LoggedCall("set_leader_format", new { count = input.Changes.Length, dry_run }, request,
                DocumentRequestTarget.FollowActive);
        }

        [McpServerTool(Name = "dwg_reposition_leaders", ReadOnly = false, Idempotent = false), Description(
            "Reposition text and the terminal of 1-100 existing plain native MLeaders, retaining the exact arrow tip. " +
            "Read fresh get_entity_properties(includeGeometry=true).reposition_snapshot first. Exact path, fingerprint, handles, owner/layer, native MText contents and geometry are guarded. " +
            "Only horizontal non-annotative MText leaders parallel to WCS XY, one leader/one straight line/two vertices, no text frame. " +
            "new_text_location is the native content anchor (possibly the right text edge), not a bounding-box corner. new_terminal is the last leader vertex, " +
            "both explicit WCS [x,y,z] in drawing units, retaining elevation. Native coupling must produce both exact targets or the transaction aborts. " +
            "dogleg_side changes its direction toward the text, preserving existing length and enable flags. " +
            "Preserves identity, text/content/height, colors, arrow and other native graphics. All targets preflight before one transaction; actual vertices/text bounds returned. " +
            "dry_run defaults true and invokes no setters. Does not save, recreate objects, route leaders or promise grouped Undo. Inspect before retry after an uncertain timeout.")]
        public static Task<string> RepositionLeaders(string expected_document, string expected_fingerprint, LeaderPositionChange[] changes, bool dry_run = true)
        {
            if (!TryBuildRequest(expected_document, expected_fingerprint, changes, dry_run, out var request, out var error))
                return Task.FromResult(JsonConvert.SerializeObject(new { ok = false, error }));
            return ToolGateway.LoggedCall("reposition_leaders", request, request);
        }
        internal static bool TryBuildRequest(string document, string fingerprint, LeaderPositionChange[] changes, bool dryRun, out JObject request, out string error)
        {
            request = null; error = null;
            try
            {
                var candidate = new JObject
                {
                    ["expected_document"] = document,
                    ["expected_fingerprint"] = fingerprint,
                    ["changes"] = JToken.Parse(System.Text.Json.JsonSerializer.Serialize(changes)),
                    ["dry_run"] = dryRun
                };
                if (!LeaderRepositionRequest.TryParse(candidate, out _, out error)) return false;
                request = candidate; return true;
            }
            catch (Exception ex) when (ex is ArgumentException || ex is System.Text.Json.JsonException) { error = ex.Message; return false; }
        }
    }

    [System.Text.Json.Serialization.JsonUnmappedMemberHandling(System.Text.Json.Serialization.JsonUnmappedMemberHandling.Disallow)]
    public sealed class LeaderFormatChangeArguments
    {
        [Required] public string handle { get; set; }
        [Required, Description("Exact format_snapshot returned by dwg_get_entity_properties.")] public LeaderFormatSnapshot expected { get; set; }
        [Description("Landing and attachment overrides.")] public LeaderFormatOptionsArguments format { get; set; }
        [Description("Editable MText properties and native contents.")] public LeaderTextFormatOptions text_format { get; set; }
    }
}
