using System;
using System.Collections.Generic;
using System.Linq;
using Bimwright.Dwg.Plugin.Drawing;
using Newtonsoft.Json.Linq;

namespace Bimwright.Dwg.Plugin.Layers
{
    public sealed class LayerFrozenChange
    {
        internal LayerFrozenChange(string layer, bool expectedFrozen, bool newFrozen)
        {
            Layer = layer;
            ExpectedFrozen = expectedFrozen;
            NewFrozen = newFrozen;
        }

        public string Layer { get; }
        public bool ExpectedFrozen { get; }
        public bool NewFrozen { get; }
    }

    // The stdio server and the in-process command use the same validation.
    public sealed class LayerFrozenInput
    {
        public const int MaxChanges = 1000;

        private LayerFrozenInput(JObject request)
        {
            ExpectedDocument = ReadString(request, "expected_document");
            if (ExpectedDocument.Length > 32768 || DrawingIdentityPolicy.NormalizeDwgPath(ExpectedDocument) == null)
                throw new ArgumentException("expected_document must be a fully qualified DWG path");

            ExpectedFingerprint = ReadString(request, "expected_fingerprint");
            if (!Guid.TryParse(ExpectedFingerprint, out var guid) || guid == Guid.Empty)
                throw new ArgumentException("expected_fingerprint must be a nonempty drawing GUID");

            DryRun = request["dry_run"] == null || ReadBoolean(request, "dry_run");
            var changes = request["changes"] as JArray;
            if (changes == null || changes.Count == 0 || changes.Count > MaxChanges)
                throw new ArgumentException("changes must contain 1-" + MaxChanges + " entries");

            var result = new List<LayerFrozenChange>(changes.Count);
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var token in changes)
            {
                var change = ReadObject(token, "change", "layer", "expected_frozen", "new_frozen");
                var name = ReadString(change, "layer");
                if (string.IsNullOrWhiteSpace(name) || name.Length > 4096 || name.Any(char.IsControl))
                    throw new ArgumentException("layer must be an exact name from dwg_list_layers");
                if (!names.Add(name))
                    throw new ArgumentException("changes must not contain duplicate layer names");
                result.Add(new LayerFrozenChange(name, ReadBoolean(change, "expected_frozen"),
                    ReadBoolean(change, "new_frozen")));
            }
            Changes = result.AsReadOnly();
            WouldChangeCount = result.Count(change => change.ExpectedFrozen != change.NewFrozen);
        }

        public string ExpectedDocument { get; }
        public string ExpectedFingerprint { get; }
        public bool DryRun { get; }
        public IReadOnlyList<LayerFrozenChange> Changes { get; }
        public int WouldChangeCount { get; }

        public static bool TryParse(JToken token, out LayerFrozenInput input, out string error)
        {
            input = null;
            error = null;
            try
            {
                input = new LayerFrozenInput(ReadObject(token, "params",
                    "expected_document", "expected_fingerprint", "changes", "dry_run"));
                return true;
            }
            catch (ArgumentException ex)
            {
                error = ex.Message;
                return false;
            }
        }

        private static JObject ReadObject(JToken token, string name, params string[] fields)
        {
            var value = token as JObject ?? throw new ArgumentException(name + " must be an object");
            foreach (var property in value.Properties())
                if (!fields.Contains(property.Name))
                    throw new ArgumentException(name + " contains an unknown field: " + property.Name);
            return value;
        }

        private static string ReadString(JObject value, string field)
        {
            if (value[field]?.Type != JTokenType.String)
                throw new ArgumentException(field + " must be a string");
            return value[field].Value<string>();
        }

        private static bool ReadBoolean(JObject value, string field)
        {
            if (value[field]?.Type != JTokenType.Boolean)
                throw new ArgumentException(field + " must be a boolean");
            return value[field].Value<bool>();
        }
    }
}
