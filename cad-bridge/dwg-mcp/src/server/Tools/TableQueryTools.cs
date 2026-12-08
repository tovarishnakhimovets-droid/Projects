using System.ComponentModel;
using System.Text.Json.Serialization;
using System.Threading.Tasks;
using Bimwright.Dwg.Plugin.Tables;
using ModelContextProtocol.Server;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Required = System.Text.Json.Serialization.JsonRequiredAttribute;

namespace Bimwright.Dwg.Server.Tools
{
    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    public sealed class TableReadRangeArguments
    {
        [Required] public int start_row { get; set; }
        [Required] public int start_column { get; set; }
        [Required] public int end_row { get; set; }
        [Required] public int end_column { get; set; }
    }

    [McpServerToolType]
    public sealed class TableQueryTools
    {
        [McpServerTool(Name = "dwg_get_excel_ole_status", ReadOnly = true, Idempotent = true), Description(
            "Read the state of an Excel OLE paste by job ID, including while AutoCAD awaits the insertion point. " +
            "Only completed confirms the new OLE object. An uncertain result requires inspecting the DWG before any further attempt.")]
        public static Task<string> GetExcelOleStatus([Description("Exact job_id returned by dwg_insert_excel_ole.")] string job_id)
        {
            if (job_id?.Length != 32 || !System.Guid.TryParseExact(job_id, "N", out var id) || id == System.Guid.Empty)
                return Task.FromResult(JsonConvert.SerializeObject(new { ok = false, error = "job_id must be a nonzero 32-character hexadecimal job ID" }));
            return ToolGateway.LoggedCall("get_excel_ole_status", new { job_id }, new { job_id });
        }

        [McpServerTool(Name = "dwg_read_table", ReadOnly = true, Idempotent = true), Description(
            "Read one native TABLE in the active drawing by handle, guarded by the exact saved path/fingerprint. " +
            "Read all cells or an inclusive zero-based range. Returns displayed and source text, formatting, " +
            "merges, field/formula, lock and data-link flags, row heights, column widths and bounds. " +
            "At most 10000 requested cells/200000 text characters. No updates, field evaluation, layout regeneration or save. " +
            "Inactive targets are refused; this reader preserves Undo/Redo through a read lock and OpenCloseTransaction.")]
        public static Task<string> ReadTable(
            [Description("Exact full path of the active saved DWG.")] string expected_document,
            [Description("Exact fingerprint from dwg_get_drawing_info.")] string expected_fingerprint,
            [Description("Exact hexadecimal TABLE handle in this drawing.")] string handle,
            [Description("Inclusive rectangle with zero-based row and column indices. Omit for the entire table.")]
            TableReadRangeArguments range = null)
        {
            var request = new JObject
            {
                ["expected_document"] = expected_document, ["expected_fingerprint"] = expected_fingerprint,
                ["handle"] = handle
            };
            if (range != null) request["range"] = JObject.FromObject(range);
            if (!TableReadInput.TryParse(request, out _, out var error)) return InputError(error);
            return ToolGateway.LoggedCall("read_table", request, request);
        }

        internal static Task<string> InputError(string error)
            => Task.FromResult(JsonConvert.SerializeObject(new { ok = false, error }));
    }
}
