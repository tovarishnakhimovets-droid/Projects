using System;
using System.Globalization;
using System.Linq;
using Bimwright.Dwg.Plugin.Drawing;
using Newtonsoft.Json.Linq;

namespace Bimwright.Dwg.Plugin.Tables
{
    /// <summary>Host-free contract for a native Excel clipboard paste into one bounded DWG area.</summary>
    public sealed class ExcelOleInput
    {
        private ExcelOleInput() { }

        public string ExpectedDocument { get; private set; }
        public string ExpectedFingerprint { get; private set; }
        public uint ClipboardSequence { get; private set; }
        public long ClipboardOwner { get; private set; }
        public int ExcelPid { get; private set; }
        public double[] InsertionPoint { get; private set; }
        public double MaxWidth { get; private set; }
        public double MaxHeight { get; private set; }
        public string Layer { get; private set; }
        public bool DryRun { get; private set; }

        public static bool TryParse(JToken parameters, out ExcelOleInput input, out string error)
        {
            input = null;
            error = null;
            if (!(parameters is JObject obj))
                return Fail("params must be an object", out error);
            var allowed = new[] { "expected_document", "expected_fingerprint", "clipboard_sequence",
                "clipboard_owner", "excel_pid", "insertion_point", "max_width", "max_height", "layer", "dry_run" };
            var unknown = obj.Properties().FirstOrDefault(field => !allowed.Contains(field.Name));
            if (unknown != null) return Fail("unknown Excel OLE parameter: " + unknown.Name, out error);

            var path = obj["expected_document"]?.Type == JTokenType.String ? obj.Value<string>("expected_document") : null;
            var fingerprint = obj["expected_fingerprint"]?.Type == JTokenType.String ? obj.Value<string>("expected_fingerprint") : null;
            if (DrawingIdentityPolicy.NormalizeDwgPath(path) == null ||
                !Guid.TryParse(fingerprint, out var guid) || guid == Guid.Empty)
                return Fail("expected_document must be a full DWG path and expected_fingerprint a nonzero GUID", out error);

            if (!ReadInteger(obj["clipboard_sequence"], 1, uint.MaxValue, out var sequence))
                return Fail("clipboard_sequence must be a positive unsigned 32-bit integer from excel_copy_range", out error);
            if (!ReadInteger(obj["excel_pid"], 1, int.MaxValue, out var pid))
                return Fail("excel_pid must be a positive process ID from excel_copy_range", out error);
            var owner = obj["clipboard_owner"]?.Type == JTokenType.String ? obj.Value<string>("clipboard_owner") : null;
            if (owner == null || !owner.StartsWith("0x", StringComparison.OrdinalIgnoreCase) || owner.Length < 3 ||
                owner.Substring(2).Any(c => !Uri.IsHexDigit(c)) ||
                !long.TryParse(owner.Substring(2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var hwnd) || hwnd <= 0)
                return Fail("clipboard_owner must be a positive 0x-prefixed window handle from excel_copy_range", out error);

            if (!(obj["insertion_point"] is JArray point) || point.Count != 3)
                return Fail("insertion_point must contain exactly three finite WCS coordinates", out error);
            var coordinates = new double[3];
            for (var i = 0; i < coordinates.Length; i++)
                if (!ReadNumber(point[i], out coordinates[i]))
                    return Fail("insertion_point must contain exactly three finite WCS coordinates", out error);
            if (!ReadNumber(obj["max_width"], out var width) || width <= 0 ||
                !ReadNumber(obj["max_height"], out var height) || height <= 0 ||
                !IsFinite(coordinates[0] + width) || !IsFinite(coordinates[1] + height))
                return Fail("max_width and max_height must define a finite positive WCS area", out error);

            var layerToken = obj["layer"];
            var layer = layerToken?.Type == JTokenType.Null ? null : layerToken;
            if (layer != null && (layer.Type != JTokenType.String || string.IsNullOrWhiteSpace(layer.Value<string>())))
                return Fail("layer must be a non-empty existing layer name", out error);
            var dryRun = obj["dry_run"];
            if (dryRun != null && dryRun.Type != JTokenType.Null && dryRun.Type != JTokenType.Boolean)
                return Fail("dry_run must be a boolean", out error);

            input = new ExcelOleInput
            {
                ExpectedDocument = path, ExpectedFingerprint = fingerprint,
                ClipboardSequence = (uint)sequence, ClipboardOwner = hwnd, ExcelPid = (int)pid,
                InsertionPoint = coordinates, MaxWidth = width, MaxHeight = height,
                Layer = layer?.Value<string>(), DryRun = dryRun?.Value<bool?>() ?? true
            };
            return true;
        }

        private static bool ReadInteger(JToken token, long min, long max, out long value)
        {
            value = 0;
            return token?.Type == JTokenType.Integer &&
                long.TryParse(token.ToString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out value) && value >= min && value <= max;
        }

        private static bool ReadNumber(JToken token, out double value)
        {
            value = 0;
            return (token?.Type == JTokenType.Float || token?.Type == JTokenType.Integer) &&
                double.TryParse(token.ToString(Newtonsoft.Json.Formatting.None), NumberStyles.Float, CultureInfo.InvariantCulture, out value) && IsFinite(value);
        }

        private static bool IsFinite(double value) => !double.IsNaN(value) && !double.IsInfinity(value);
        private static bool Fail(string message, out string error) { error = message; return false; }
    }
}
