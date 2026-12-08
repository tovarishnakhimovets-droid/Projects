#nullable enable
using System;
using System.ComponentModel;
using System.Threading;
using System.Threading.Tasks;
using Bimwright.Dwg.Plugin;
using Bimwright.Dwg.Plugin.Drawing;
using ModelContextProtocol.Server;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Bimwright.Dwg.Server.Tools
{
    [McpServerToolType]
    public class DocumentTools
    {
        private static readonly SemaphoreSlim SelectionGate = new SemaphoreSlim(1, 1);

        [McpServerTool(Name = "dwg_list_documents", ReadOnly = true, Idempotent = true), Description(
            "List the DWGs already open in this AutoCAD process, including opaque document_id, path, " +
            "fingerprint, active/read-only flags and supported inactive read commands. Does not open, " +
            "activate, close, save or change any document. Works even when a previous selection is stale.")]
        public static Task<string> ListDocuments()
            => ToolGateway.LoggedCall("list_documents", new { }, new { }, DocumentRequestTarget.FollowActive);

        [McpServerTool(Name = "dwg_use_document", ReadOnly = true, Idempotent = true), Description(
            "Choose the open DWG used by subsequent tools in this MCP server session without changing " +
            "the user's active AutoCAD tab, selection or view. Use a fresh document_id from dwg_list_documents; " +
            "omit it or pass null to follow the active tab again, including when no DWGs are open. " +
            "Only documented database read commands support an inactive target; other commands refuse. " +
            "Closed/reopened documents and plugin restarts invalidate IDs; there is no fallback to another DWG.")]
        public static Task<string> UseDocument(
            [Description("Opaque document_id from dwg_list_documents, or null/omission to follow the active DWG.")] string? document_id = null)
            => WithSelectionGate(() => UseDocumentCore(document_id,
                target => ToolGateway.LoggedCall("use_document", new { document_id }, new { }, target),
                target => ServerState.DocumentTarget = target));

        // Serializes explicit UI changes with logical document selection in this MCP process.
        internal static async Task<string> WithSelectionGate(Func<Task<string>> command)
        {
            await SelectionGate.WaitAsync();
            try
            {
                return await command();
            }
            finally
            {
                SelectionGate.Release();
            }
        }

        // Native resolution must succeed before a new selection becomes visible to other calls.
        internal static async Task<string> UseDocumentCore(string? documentId,
            Func<DocumentRequestTarget, Task<string>> send, Action<DocumentRequestTarget> select)
        {
            if (!DocumentRequestTarget.TryCreate(documentId, out var target, out var error))
                return Failure(error);

            var json = await send(target);
            McpResponse? response;
            try { response = JsonConvert.DeserializeObject<McpResponse>(json); }
            catch (JsonException) { return Failure("invalid response while selecting the drawing"); }
            if (response == null) return Failure("empty response while selecting the drawing");
            if (!response.Ok) return json;

            if (target.DocumentId != null)
            {
                var descriptor = response.Result as JObject;
                if (descriptor?["document_id"]?.Type != JTokenType.String ||
                    !DocumentRequestTarget.TryCreate(descriptor.Value<string>("document_id"), out var resolved, out _) ||
                    resolved.DocumentId != target.DocumentId)
                    return Failure("plugin did not confirm the requested document_id");
            }

            select(target);
            return json;
        }

        internal static string Failure(string error)
            => JsonConvert.SerializeObject(new McpResponse { Ok = false, Error = error });
    }

    [McpServerToolType]
    public sealed class DocumentWriteTools
    {
        [McpServerTool(Name = "dwg_open_document", ReadOnly = false, Idempotent = false), Description(
            "Explicitly open a DWG by absolute path in this AutoCAD process and activate its tab, or activate " +
            "the matching open tab. Opening defaults to read-only. An existing tab keeps its open mode. " +
            "The receipt reports the actual read-only state. On success this MCP session follows the active tab. " +
            "Never saves or closes drawings.")]
        public static Task<string> OpenDocument(
            [Description("Absolute path to an existing .dwg file on the AutoCAD computer.")] string document_path,
            [Description("Open a new tab read-only by default. Use false when editing is needed.")] bool read_only = true)
        {
            if (ServerState.IsReadOnly) return Task.FromResult(ServerState.ReadOnlyError("dwg_open_document"));
            var request = JObject.FromObject(new { document_path, read_only });
            if (!DocumentControlInput.TryParseOpen(request, out var documentPath, out _, out var error))
                return Task.FromResult(DocumentTools.Failure(error));
            return ChangeDocument("open_document", request, documentPath, null);
        }

        [McpServerTool(Name = "dwg_activate_document", ReadOnly = false, Idempotent = false), Description(
            "Explicitly switch the user's AutoCAD tab to an already open drawing by fresh document_id. " +
            "On success this MCP session follows the active tab. " +
            "Never opens, saves or closes any drawings. For routing MCP operations without changing the tab, use dwg_use_document.")]
        public static Task<string> ActivateDocument(
            [Description("Opaque document_id from dwg_list_documents.")] string document_id)
        {
            if (ServerState.IsReadOnly) return Task.FromResult(ServerState.ReadOnlyError("dwg_activate_document"));
            var request = JObject.FromObject(new { document_id });
            if (!DocumentControlInput.TryParseActivate(request, out var documentId, out var error))
                return Task.FromResult(DocumentTools.Failure(error));
            return ChangeDocument("activate_document", request, null, documentId);
        }

        private static Task<string> ChangeDocument(string command, JObject request, string? documentPath, string? documentId)
            => DocumentTools.WithSelectionGate(() => ChangeDocumentCore(documentPath, documentId,
                () => ToolGateway.LoggedCall(command, new { }, request, DocumentRequestTarget.FollowActive),
                target => ServerState.DocumentTarget = target));

        internal static async Task<string> ChangeDocumentCore(string? expectedPath, string? expectedId,
            Func<Task<string>> send, Action<DocumentRequestTarget> select)
        {
            var json = await send();
            McpResponse? response;
            try { response = JsonConvert.DeserializeObject<McpResponse>(json); }
            catch (JsonException) { return DocumentTools.Failure("invalid response while activating the drawing"); }
            if (response == null) return DocumentTools.Failure("empty response while activating the drawing");
            if (!response.Ok) return json;

            var descriptor = (response.Result as JObject)?["document"] as JObject;
            if (descriptor?["is_active"]?.Type != JTokenType.Boolean || !descriptor.Value<bool>("is_active") ||
                descriptor["document_id"]?.Type != JTokenType.String ||
                !DocumentRoutingPolicy.TryNormalizeDocumentId(descriptor.Value<string>("document_id"), out var documentId) ||
                (expectedId != null && documentId != expectedId) ||
                (expectedPath != null && !MatchesPath(descriptor, expectedPath)))
                return DocumentTools.Failure("plugin did not confirm the requested active document");

            select(DocumentRequestTarget.FollowActive);
            return json;
        }

        private static bool MatchesPath(JObject descriptor, string expectedPath)
            => descriptor["document_path"]?.Type == JTokenType.String &&
               string.Equals(DrawingIdentityPolicy.NormalizeDwgPath(descriptor.Value<string>("document_path")),
                   expectedPath, StringComparison.OrdinalIgnoreCase);
    }
}
