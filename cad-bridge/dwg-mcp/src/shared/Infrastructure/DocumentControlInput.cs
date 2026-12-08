using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Bimwright.Dwg.Plugin.Drawing;
using Newtonsoft.Json.Linq;

namespace Bimwright.Dwg.Plugin
{
    public static class DocumentControlInput
    {
        private static readonly char[] InvalidPathCharacters = { '"', '<', '>', '|', '*', '?', ':' };
        private static readonly HashSet<string> DeviceNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "CON", "PRN", "AUX", "NUL", "CONIN$", "CONOUT$"
        };

        public static bool TryParseOpen(JToken token, out string documentPath, out bool readOnly, out string error)
        {
            documentPath = null;
            readOnly = true;
            if (!TryReadObject(token, out var request, out error, "document_path", "read_only")) return false;

            var path = request["document_path"];
            var normalizedPath = path?.Type == JTokenType.String ? NormalizeFilePath(path.Value<string>()) : null;
            if (normalizedPath == null)
            {
                error = "document_path must be a fully qualified DWG file path on a drive or UNC share";
                return false;
            }

            var readOnlyToken = request["read_only"];
            if (readOnlyToken != null && readOnlyToken.Type != JTokenType.Boolean)
            {
                error = "read_only must be a boolean";
                return false;
            }

            documentPath = normalizedPath;
            readOnly = readOnlyToken == null || readOnlyToken.Value<bool>();
            return true;
        }

        public static bool TryParseActivate(JToken token, out string documentId, out string error)
        {
            documentId = null;
            if (!TryReadObject(token, out var request, out error, "document_id")) return false;
            var id = request["document_id"];
            if (id?.Type == JTokenType.String &&
                DocumentRoutingPolicy.TryNormalizeDocumentId(id.Value<string>(), out documentId))
                return true;
            error = "document_id must be a nonzero GUID returned by dwg_list_documents";
            return false;
        }

        private static bool TryReadObject(JToken token, out JObject request, out string error, params string[] fields)
        {
            request = token as JObject;
            if (request == null)
            {
                error = "params must be an object";
                return false;
            }
            foreach (var property in request.Properties())
            {
                if (fields.Contains(property.Name)) continue;
                error = "params contains an unknown field: " + property.Name;
                return false;
            }
            error = null;
            return true;
        }

        private static string NormalizeFilePath(string value)
        {
            if (string.IsNullOrWhiteSpace(value) || value.Length > 32767 || value.Any(char.IsControl))
                return null;

            var path = value.Replace('/', '\\');
            bool drive = path.Length >= 3 && (path[0] is >= 'A' and <= 'Z' or >= 'a' and <= 'z') &&
                path[1] == ':' && path[2] == '\\';
            if (!drive && !HasUncFilePath(path)) return null;
            if (path.IndexOfAny(InvalidPathCharacters, drive ? 2 : 0) >= 0) return null;

            var normalized = DrawingIdentityPolicy.NormalizeDwgPath(path);
            return normalized == null || IsDeviceName(Path.GetFileName(normalized)) ? null : normalized;
        }

        private static bool HasUncFilePath(string path)
        {
            if (!path.StartsWith(@"\\", StringComparison.Ordinal)) return false;
            int serverEnd = path.IndexOf('\\', 2);
            if (serverEnd <= 2 || !IsUncComponent(path.Substring(2, serverEnd - 2))) return false;
            int shareEnd = path.IndexOf('\\', serverEnd + 1);
            return shareEnd > serverEnd + 1 && IsUncComponent(path.Substring(serverEnd + 1, shareEnd - serverEnd - 1));
        }

        private static bool IsUncComponent(string name) =>
            !string.IsNullOrWhiteSpace(name) && name != "." && name != "..";

        private static bool IsDeviceName(string fileName)
        {
            // Windows resolves reserved names even when a file extension is present.
            int extension = fileName.IndexOf('.');
            var stem = (extension >= 0 ? fileName.Substring(0, extension) : fileName).TrimEnd(' ');
            if (DeviceNames.Contains(stem)) return true;
            return stem.Length == 4 &&
                (stem.StartsWith("COM", StringComparison.OrdinalIgnoreCase) || stem.StartsWith("LPT", StringComparison.OrdinalIgnoreCase)) &&
                (stem[3] is >= '1' and <= '9' or '¹' or '²' or '³');
        }
    }
}
