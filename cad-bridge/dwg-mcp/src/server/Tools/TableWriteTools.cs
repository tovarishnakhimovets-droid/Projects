using System.ComponentModel;
using System.Text.Json.Serialization;
using System.Threading.Tasks;
using Bimwright.Dwg.Plugin.Tables;
using ModelContextProtocol.Server;
using Newtonsoft.Json.Linq;
using Required = System.Text.Json.Serialization.JsonRequiredAttribute;

namespace Bimwright.Dwg.Server.Tools
{
    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    public sealed class TableCellChangeArguments
    {
        [Required] public int row { get; set; }
        [Required] public int column { get; set; }
        [Required, Description("Exact displayed_text from a fresh TABLE read. Empty string expects a blank cell.")]
        public string expected_text { get; set; }
        [Required, Description("Literal Unicode text with LF line breaks. Empty string clears the cell.")]
        public string new_text { get; set; }
    }

    [McpServerToolType]
    public sealed class TableWriteTools
    {
        [McpServerTool(Name = "dwg_write_table_cells", ReadOnly = false, Idempotent = false), Description(
            "Replace text in 1-1000 unique cells of one existing native TABLE in the active saved DWG. " +
            "Read the target range with dwg_read_table first. Compare expected_text to the cell's exact displayed_text. " +
            "Locked cells, data links, fields, formulas, merged non-anchors and unsupported content refuse the entire package. " +
            "dry_run defaults to true. A write preflights every cell, applies all replacements in one transaction and checks readback before commit. " +
            "Preserves row and column sizes, styles, merges and neighboring cells. No clipboard, UI prompts or DWG save.")]
        public static Task<string> WriteTableCells(
            [Description("Exact full path of the active saved DWG.")] string expected_document,
            [Description("Exact fingerprint from dwg_get_drawing_info.")] string expected_fingerprint,
            [Description("Exact hexadecimal TABLE handle in this drawing.")] string handle,
            [Description("Unique cell replacements using zero-based row and column indices.")] TableCellChangeArguments[] changes,
            [Description("Preflight only. Set false to apply the complete batch.")] bool dry_run = true)
        {
            if (ServerState.IsReadOnly) return Task.FromResult(ServerState.ReadOnlyError("dwg_write_table_cells"));
            var request = new JObject
            {
                ["expected_document"] = expected_document, ["expected_fingerprint"] = expected_fingerprint,
                ["handle"] = handle, ["dry_run"] = dry_run,
                ["changes"] = changes == null ? (JToken)JValue.CreateNull() : JArray.FromObject(changes)
            };
            if (!TableWriteInput.TryParse(request, out var input, out var error)) return TableQueryTools.InputError(error);
            return ToolGateway.LoggedCall("write_table_cells", new { handle, count = input.Changes.Count, dry_run }, request);
        }
    }
}
