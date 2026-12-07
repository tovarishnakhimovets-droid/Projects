using System.ComponentModel;
using System.Text.Json.Serialization;
using System.Threading.Tasks;
using Bimwright.Dwg.Plugin.Layers;
using ModelContextProtocol.Server;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Required = System.Text.Json.Serialization.JsonRequiredAttribute;

namespace Bimwright.Dwg.Server.Tools
{
    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    public sealed class LayerFrozenChangeArguments
    {
        [Required, Description("Exact name from dwg_list_layers, including any XREF prefix.")]
        public string layer { get; set; }
        [Required, Description("Expected is_frozen value from dwg_list_layers.")]
        public bool expected_frozen { get; set; }
        [Required, Description("True to freeze globally, false to thaw globally.")]
        public bool new_frozen { get; set; }
    }

    [McpServerToolType]
    public sealed class LayerFrozenTools
    {
        [McpServerTool(Name = "dwg_set_layer_frozen", ReadOnly = false, Idempotent = false), Description(
            "Globally freeze or thaw 1-1000 layers in the active DWG, including XREF-dependent layers. " +
            "Read exact names and is_frozen states with dwg_list_layers first. dry_run defaults to true. " +
            "A write preflights every layer, commits all changes in one transaction and verifies native readback before commit. " +
            "The active DWG is not saved and reference DWG files are not changed.")]
        public static Task<string> SetLayerFrozen(
            [Description("Exact full path of the active saved DWG.")] string expected_document,
            [Description("Exact fingerprint from dwg_get_drawing_info.")] string expected_fingerprint,
            [Description("Unique exact layer names with expected and requested frozen states.")] LayerFrozenChangeArguments[] changes,
            [Description("Preflight only. Set false to apply the complete batch.")] bool dry_run = true)
        {
            if (ServerState.IsReadOnly) return Task.FromResult(ServerState.ReadOnlyError("dwg_set_layer_frozen"));
            var request = new JObject
            {
                ["expected_document"] = expected_document,
                ["expected_fingerprint"] = expected_fingerprint,
                ["changes"] = changes == null ? (JToken)JValue.CreateNull() : JArray.FromObject(changes),
                ["dry_run"] = dry_run
            };
            if (!LayerFrozenInput.TryParse(request, out var input, out var error))
                return Task.FromResult(JsonConvert.SerializeObject(new { ok = false, error }));
            return ToolGateway.LoggedCall("set_layer_frozen", new { count = input.Changes.Count, dry_run },
                request, DocumentRequestTarget.FollowActive);
        }
    }
}
