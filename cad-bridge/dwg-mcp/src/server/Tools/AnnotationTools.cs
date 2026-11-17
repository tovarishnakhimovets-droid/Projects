// Modified by the CAD team (2026-10-09): text/style tools; see cad-bridge/docs/TOOLS.md#text.
using System.ComponentModel;
using System.Threading.Tasks;
using ModelContextProtocol.Server;
using Newtonsoft.Json;
using Bimwright.Dwg.Plugin.Tables;

namespace Bimwright.Dwg.Server.Tools
{
    [McpServerToolType]
    public class AnnotationTools
    {
        // Preserve existing C# callers; the only MCP registration lives in TextCreationTools.
        public static Task<string> CreateText(
            [Description("Text content to create.")] string text,
            [Description("JSON point object, e.g. {\"x\":0,\"y\":0,\"z\":0}.")] string position,
            [Description("Optional text height.")] double? height = null,
            [Description("Optional text rotation in degrees.")] double? rotation = null,
            [Description("Optional target layer name.")] string layer = null,
            [Description("Optional ACI color index for the new entity. Valid range: 1-256.")] int? color_index = null)
            => TextCreationTools.CreateText(text, position, height, rotation, layer, color_index);

        // Compatibility wrapper; drawing and annotation register TextCreationTools only once.
        public static Task<string> CreateMText(
            [Description("MText content to create.")] string text,
            [Description("JSON point object, e.g. {\"x\":0,\"y\":0,\"z\":0}.")] string location,
            [Description("Optional MText width.")] double? width = null,
            [Description("Optional text height.")] double? height = null,
            [Description("Optional text rotation in degrees.")] double? rotation = null,
            [Description("Optional target layer name.")] string layer = null,
            [Description("Optional ACI color index for the new entity. Valid range: 1-256.")] int? color_index = null)
            => TextCreationTools.CreateMText(text, location, width, height, rotation, layer, color_index);

        // Compatibility helper; the sole MCP registration is in TextCreationTools.
        public static Task<string> CreateLeader(string points, string text = null,
            string layer = null, int? color_index = null)
            => TextCreationTools.CreateLeader(points, text, layer, color_index);

        [McpServerTool(Name = "dwg_insert_excel_ole", ReadOnly = false, Idempotent = false), Description(
            "Embed the exact range copied by Office MCP excel_copy_range as one Excel OLE object in the active DWG. " +
            "Pass its clipboard_sequence, clipboard_owner and excel_pid unchanged. Choose insertion_point at the lower-left " +
            "corner of the available WCS area and max_width/max_height in drawing units. Placement is automatic and preserves proportions. " +
            "Dry run validates the DWG, layer and clipboard. With dry_run=false, native paste and fitting run without placement prompts. " +
            "Queued means accepted, not pasted. Poll dwg_get_excel_ole_status by job_id; only completed confirms an embedded Excel OLE. " +
            "No save. Never retry a timeout or uncertain paste automatically.")]
        public static Task<string> InsertExcelOle(
            [Description("Exact document_path of the active saved DWG from a fresh dwg_get_drawing_info.")] string expected_document,
            [Description("Exact fingerprint from dwg_get_drawing_info.")] string expected_fingerprint,
            [Description("Exact Windows clipboard sequence from Office MCP excel_copy_range.")] long clipboard_sequence,
            [Description("Exact 0x-prefixed owner window handle from Office MCP excel_copy_range.")] string clipboard_owner,
            [Description("Exact Excel process ID from Office MCP excel_copy_range.")] int excel_pid,
            [Description("Lower-left corner [x,y,z] of the target area in WCS drawing units.")] double[] insertion_point,
            [Description("Positive maximum width of the target area in drawing units.")] double max_width,
            [Description("Positive maximum height of the target area in drawing units.")] double max_height,
            [Description("Existing target layer; defaults to the current layer.")] string layer = null,
            [Description("Preflight only; set false to queue automatic native OLE insertion.")] bool dry_run = true)
        {
            if (ServerState.IsReadOnly) return Task.FromResult(ServerState.ReadOnlyError("dwg_insert_excel_ole"));
            var request = new { expected_document, expected_fingerprint, clipboard_sequence, clipboard_owner,
                excel_pid, insertion_point, max_width, max_height, layer, dry_run };
            if (!ExcelOleInput.TryParse(Newtonsoft.Json.Linq.JObject.FromObject(request), out _, out var error))
                return Task.FromResult(JsonConvert.SerializeObject(new { ok = false, error }));
            return ToolGateway.LoggedCall("insert_excel_ole", request, request);
        }
    }
}
