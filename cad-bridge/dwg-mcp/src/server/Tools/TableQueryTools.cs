using System.ComponentModel;
using System.Threading.Tasks;
using ModelContextProtocol.Server;
using Newtonsoft.Json;

namespace Bimwright.Dwg.Server.Tools
{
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
            "Returns all plain cell texts, row heights, column widths, merges, formatting and bounds. " +
            "At most 10000 cells/200000 text characters. No updates, field evaluation, layout regeneration or save. " +
            "Inactive targets are refused; this reader preserves Undo/Redo through a read lock and OpenCloseTransaction.")]
        public static Task<string> ReadTable(string expected_document, string expected_fingerprint, string handle)
        {
            var request = new { expected_document, expected_fingerprint, handle };
            return ToolGateway.LoggedCall("read_table", request, request);
        }
    }
}
