using System;
using System.Collections.Generic;
using System.Linq;
using Bimwright.Dwg.Plugin.Cad;
using Newtonsoft.Json.Linq;

namespace Bimwright.Dwg.Plugin.Documents
{
    // Both endpoints validate the same wire contract before resolving native documents.
    internal sealed class CopyBetweenDocumentsInput
    {
        internal const int MaxHandles = 200;

        private CopyBetweenDocumentsInput(JObject request)
        {
            RequireKnownFields(request, "request", "source_document_id", "source_fingerprint", "target_document_id",
                "target_fingerprint", "handles", "target_layout", "base_point", "insertion_point", "scale", "dry_run");

            SourceDocumentId = ReadDocumentId(request, "source_document_id");
            TargetDocumentId = ReadDocumentId(request, "target_document_id");
            if (SourceDocumentId == TargetDocumentId)
                throw new ArgumentException("source and target must be different open documents");

            SourceFingerprint = ReadFingerprint(request, "source_fingerprint");
            TargetFingerprint = ReadFingerprint(request, "target_fingerprint");
            var handles = request["handles"] as JArray;
            if (handles == null || handles.Count == 0 || handles.Count > MaxHandles)
                throw new ArgumentException($"handles must be an array of 1-{MaxHandles} distinct AutoCAD handles");

            var strings = new string[handles.Count];
            var values = new long[handles.Count];
            var seen = new HashSet<long>();
            for (var index = 0; index < handles.Count; index++)
            {
                var handle = handles[index].Type == JTokenType.String ? handles[index].Value<string>() : null;
                if (handle == null || handle.Length > 16 ||
                    !CadWire.TryParseHandleValue(handle, out var value, out _) || value == 0)
                    throw new ArgumentException($"handles[{index}] must be a positive hexadecimal handle of at most 16 characters");
                if (!seen.Add(value))
                    throw new ArgumentException($"handles[{index}] repeats an earlier handle");
                strings[index] = handle;
                values[index] = value;
            }
            Handles = Array.AsReadOnly(strings);
            HandleValues = Array.AsReadOnly(values);

            TargetLayout = ReadString(request, "target_layout");
            if (string.IsNullOrWhiteSpace(TargetLayout) || TargetLayout.Length > 255 || TargetLayout.Any(char.IsControl))
                throw new ArgumentException("target_layout must be an exact existing layout name of 1-255 characters");
            BasePoint = ReadPoint(request, "base_point");
            InsertionPoint = ReadPoint(request, "insertion_point");

            var scale = request["scale"];
            if (scale?.Type != JTokenType.Integer && scale?.Type != JTokenType.Float)
                throw new ArgumentException("scale must be a finite positive number");
            Scale = scale.Value<double>();
            if (Scale <= 0 || double.IsNaN(Scale) || double.IsInfinity(Scale))
                throw new ArgumentException("scale must be a finite positive number");

            var dryRun = request["dry_run"];
            if (dryRun != null && dryRun.Type != JTokenType.Boolean)
                throw new ArgumentException("dry_run must be a Boolean");
            DryRun = dryRun == null || dryRun.Value<bool>();
        }

        internal string SourceDocumentId { get; }
        internal string TargetDocumentId { get; }
        internal Guid SourceFingerprint { get; }
        internal Guid TargetFingerprint { get; }
        internal IReadOnlyList<string> Handles { get; }
        internal IReadOnlyList<long> HandleValues { get; }
        internal string TargetLayout { get; }
        internal CadPointInput BasePoint { get; }
        internal CadPointInput InsertionPoint { get; }
        internal double Scale { get; }
        internal bool DryRun { get; }

        internal static bool TryParse(JToken token, out CopyBetweenDocumentsInput input, out string error)
        {
            input = null;
            error = null;
            try
            {
                input = new CopyBetweenDocumentsInput(token as JObject ?? throw new ArgumentException("request must be an object"));
                return true;
            }
            catch (ArgumentException ex) { error = ex.Message; }
            catch (Exception ex) when (ex is InvalidCastException || ex is OverflowException || ex is FormatException)
            { error = "base_point, insertion_point and scale must use finite numeric values"; }
            return false;
        }

        private static string ReadDocumentId(JObject request, string field)
        {
            if (!DocumentRoutingPolicy.TryNormalizeDocumentId(ReadString(request, field), out var id))
                throw new ArgumentException(field + " must be a nonzero document_id from dwg_list_documents");
            return id;
        }

        private static Guid ReadFingerprint(JObject request, string field)
        {
            var fingerprint = ReadString(request, field);
            if (fingerprint.Length > 38 || !Guid.TryParse(fingerprint, out var id) || id == Guid.Empty)
                throw new ArgumentException(field + " must be a nonzero drawing fingerprint from dwg_list_documents");
            return id;
        }

        private static CadPointInput ReadPoint(JObject request, string field)
        {
            if (!(request[field] is JObject point))
                throw new ArgumentException(field + " must be an object with numeric x and y fields");
            RequireKnownFields(point, field, "x", "y", "z");
            if (point["z"]?.Type == JTokenType.Null)
                throw new ArgumentException(field + " z must be numeric when provided");
            if (!CadWire.TryParsePoint(point, out var value, out var error))
                throw new ArgumentException(field + ": " + error);
            return value;
        }

        private static string ReadString(JObject request, string field)
        {
            if (request[field]?.Type != JTokenType.String)
                throw new ArgumentException(field + " must be a string");
            return request[field].Value<string>();
        }

        private static void RequireKnownFields(JObject value, string owner, params string[] fields)
        {
            foreach (var property in value.Properties())
                if (!fields.Contains(property.Name))
                    throw new ArgumentException(owner + " contains an unknown field: " + property.Name);
        }
    }
}
