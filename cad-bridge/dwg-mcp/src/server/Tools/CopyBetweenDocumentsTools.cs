using System.ComponentModel;
using System.Text.Json.Serialization;
using System.Threading.Tasks;
using Bimwright.Dwg.Plugin.Documents;
using ModelContextProtocol.Server;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using JsonRequired = System.Text.Json.Serialization.JsonRequiredAttribute;

namespace Bimwright.Dwg.Server.Tools
{
    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    public sealed class CopyBetweenDocumentsPoint
    {
        [JsonRequired] public double x { get; set; }
        [JsonRequired] public double y { get; set; }
        public double z { get; set; }
    }

    [McpServerToolType]
    public sealed class CopyBetweenDocumentsTools
    {
        [McpServerTool(Name = "dwg_copy_between_documents", ReadOnly = false, Idempotent = false), Description(
            "Preflight or copy editable blocks with attributes, polylines and hatches between two open DWGs. " +
            "Checks symbol name conflicts and includes associated hatch boundaries. A successful write returns source-to-target " +
            "handle mappings. Dry run is the default and supports an inactive target. For a write, the target drawing must " +
            "already be active, and the source can remain inactive. Never saves a drawing or changes the active tab.")]
        public static Task<string> CopyBetweenDocuments(
            [Description("Source document_id from dwg_list_documents.")] string source_document_id,
            [Description("Source fingerprint from dwg_list_documents.")] string source_fingerprint,
            [Description("Target document_id from dwg_list_documents.")] string target_document_id,
            [Description("Target fingerprint from dwg_list_documents.")] string target_fingerprint,
            [Description("1-200 distinct positive hexadecimal source handles.")] string[] handles,
            [Description("Exact existing target layout name. Use Model for model space.")] string target_layout,
            [Description("Source base point in WCS drawing units. Omitted z defaults to zero.")] CopyBetweenDocumentsPoint base_point,
            [Description("Target insertion point in WCS drawing units. Omitted z defaults to zero.")] CopyBetweenDocumentsPoint insertion_point,
            [Description("Finite positive uniform scale in drawing units.")] double scale,
            [Description("Validate the request and symbol dependencies without writing. Set false to apply.")] bool dry_run = true)
        {
            if (ServerState.IsReadOnly) return Task.FromResult(ServerState.ReadOnlyError("dwg_copy_between_documents"));

            var request = JObject.FromObject(new
            {
                source_document_id, source_fingerprint, target_document_id, target_fingerprint,
                handles, target_layout, base_point, insertion_point, scale, dry_run
            });
            if (!CopyBetweenDocumentsInput.TryParse(request, out var input, out var error))
                return Task.FromResult(JsonConvert.SerializeObject(new McpResponse { Ok = false, Error = error }));

            return ToolGateway.LoggedCall("copy_between_documents", new { count = input.Handles.Count, dry_run },
                request, DocumentRequestTarget.FollowActive);
        }
    }
}
