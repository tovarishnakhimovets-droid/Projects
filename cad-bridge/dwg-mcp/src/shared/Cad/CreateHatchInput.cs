using System;
using System.Globalization;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace Bimwright.Dwg.Plugin.Cad
{
    /// <summary>Host-free validation shared by the MCP facade and AutoCAD handler.</summary>
    public sealed class CreateHatchInput
    {
        private CreateHatchInput() { }

        public string Pattern { get; private set; } = "SOLID";
        public double Scale { get; private set; } = 1;
        public double AngleDegrees { get; private set; }
        public double[] Origin { get; private set; }
        public bool DryRun { get; private set; }
        public string Document { get; private set; }
        public string Fingerprint { get; private set; }
        public bool Guarded => Document != null;

        private static bool Number(JToken token, double min, double max, out double value)
        {
            value = 0;
            if (token?.Type != JTokenType.Float && token?.Type != JTokenType.Integer) return false;
            if (!double.TryParse(token.ToString(Newtonsoft.Json.Formatting.None), NumberStyles.Float,
                CultureInfo.InvariantCulture, out value)) return false;
            return value >= min && value <= max;
        }

        private string ParsePattern(JObject obj)
        {
            if (IsProvided(obj["pattern_name"]))
            {
                if (obj["pattern_name"].Type != JTokenType.String) return "pattern_name must be a string";
                Pattern = obj["pattern_name"].Value<string>().ToUpperInvariant();
                if (Pattern.Length < 1 || Pattern.Length > 31 ||
                    Pattern.Any(c => !(c >= 'A' && c <= 'Z' || c >= '0' && c <= '9' || c == '-' || c == '_')))
                    return "pattern_name must be a predefined AutoCAD name (1-31 ASCII letters, digits, - or _)";
            }
            if (Pattern == "SOLID" && (IsProvided(obj["pattern_scale"]) ||
                IsProvided(obj["angle_degrees"]) || IsProvided(obj["origin"])))
                return "SOLID does not support pattern_scale, angle_degrees or origin";
            if (IsProvided(obj["pattern_scale"]))
            {
                if (!Number(obj["pattern_scale"], 1e-8, 1e8, out var scale))
                    return "pattern_scale must be between 1e-8 and 1e8";
                Scale = scale;
            }
            if (IsProvided(obj["angle_degrees"]))
            {
                if (!Number(obj["angle_degrees"], -360, 360, out var angle))
                    return "angle_degrees must be between -360 and 360";
                AngleDegrees = angle;
            }
            if (IsProvided(obj["origin"]))
            {
                if (!(obj["origin"] is JArray xy) || xy.Count != 2 ||
                    !Number(xy[0], -1e10, 1e10, out var x) || !Number(xy[1], -1e10, 1e10, out var y))
                    return "origin must contain two numeric plane coordinates within +/-1e10";
                Origin = new[] { x, y };
            }

            // Preserve legacy SOLID writes. Every extended request requires drawing identity.
            if (Pattern == "SOLID" && !IsProvided(obj["dry_run"]) &&
                !IsProvided(obj["expected_document"]) && !IsProvided(obj["expected_fingerprint"])) return null;
            if (obj["expected_document"]?.Type != JTokenType.String ||
                string.IsNullOrWhiteSpace(obj.Value<string>("expected_document")))
                return "expected_document must identify the active drawing";
            Document = obj.Value<string>("expected_document");
            if (obj["expected_fingerprint"]?.Type != JTokenType.String ||
                !Guid.TryParse(obj.Value<string>("expected_fingerprint"), out var id) || id == Guid.Empty)
                return "expected_fingerprint must be a nonempty drawing GUID";
            Fingerprint = obj.Value<string>("expected_fingerprint");
            if (IsProvided(obj["dry_run"]) && obj["dry_run"].Type != JTokenType.Boolean)
                return "dry_run must be boolean";
            DryRun = obj.Value<bool?>("dry_run") ?? true;
            return null;
        }

        public string BoundaryHandle { get; private set; }
        public long BoundaryHandleValue { get; private set; }
        public string Layer { get; private set; }
        public int? ColorIndex { get; private set; }
        public int[] ColorRgb { get; private set; }
        public bool Associative { get; private set; }
        public string DrawOrder { get; private set; }

        public static bool TryParse(JToken parameters, out CreateHatchInput input, out string error)
        {
            input = null;
            error = null;
            if (!(parameters is JObject obj))
            {
                error = "params must be an object";
                return false;
            }

            var handleToken = obj["boundary_handle"];
            if (handleToken?.Type != JTokenType.String)
            {
                error = "boundary_handle must be a non-empty hexadecimal string";
                return false;
            }

            var handle = handleToken.Value<string>();
            if (string.IsNullOrEmpty(handle) || handle.Any(c => !Uri.IsHexDigit(c)) ||
                !long.TryParse(handle, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var handleValue) ||
                handleValue <= 0L)
            {
                error = "boundary_handle must be a positive hexadecimal handle in the supported range, without whitespace";
                return false;
            }

            string layer = null;
            var layerToken = obj["layer"];
            if (IsProvided(layerToken))
            {
                if (layerToken.Type != JTokenType.String || string.IsNullOrWhiteSpace(layerToken.Value<string>()))
                {
                    error = "layer must be a non-empty layer name";
                    return false;
                }
                layer = layerToken.Value<string>();
            }

            var indexToken = obj["color_index"];
            var rgbToken = obj["color_rgb"];
            if (IsProvided(indexToken) && IsProvided(rgbToken))
            {
                error = "color_index and color_rgb are mutually exclusive";
                return false;
            }

            int? colorIndex = null;
            if (IsProvided(indexToken))
            {
                if (!TryReadInteger(indexToken, 1, 256, out var index))
                {
                    error = "color_index must be an integer ACI color index between 1 and 256";
                    return false;
                }
                colorIndex = index;
            }

            int[] colorRgb = null;
            if (IsProvided(rgbToken))
            {
                if (!(rgbToken is JArray rgb) || rgb.Count != 3)
                {
                    error = "color_rgb must be an array of exactly three integers between 0 and 255";
                    return false;
                }
                colorRgb = new int[3];
                for (var i = 0; i < colorRgb.Length; i++)
                {
                    if (!TryReadInteger(rgb[i], 0, 255, out colorRgb[i]))
                    {
                        error = "color_rgb[" + i + "] must be an integer between 0 and 255";
                        return false;
                    }
                }
            }

            var associative = true;
            var associativeToken = obj["associative"];
            if (IsProvided(associativeToken))
            {
                if (associativeToken.Type != JTokenType.Boolean)
                {
                    error = "associative must be a boolean";
                    return false;
                }
                associative = associativeToken.Value<bool>();
            }

            var drawOrder = "above_entities";
            var orderToken = obj["draw_order"];
            if (IsProvided(orderToken))
            {
                if (orderToken.Type != JTokenType.String ||
                    (orderToken.Value<string>() != "above_entities" && orderToken.Value<string>() != "below_entities"))
                {
                    error = "draw_order must be above_entities or below_entities";
                    return false;
                }
                drawOrder = orderToken.Value<string>();
            }

            input = new CreateHatchInput
            {
                BoundaryHandle = handle,
                BoundaryHandleValue = handleValue,
                Layer = layer,
                ColorIndex = colorIndex,
                ColorRgb = colorRgb,
                Associative = associative,
                DrawOrder = drawOrder
            };
            error = input.ParsePattern(obj);
            if (error != null) input = null;
            return error == null;
        }

        private static bool IsProvided(JToken token)
            => token != null && token.Type != JTokenType.Null;

        private static bool TryReadInteger(JToken token, int minimum, int maximum, out int value)
        {
            value = 0;
            if (token?.Type != JTokenType.Integer)
                return false;
            try
            {
                var number = token.Value<long>();
                if (number < minimum || number > maximum)
                    return false;
                value = (int)number;
                return true;
            }
            catch (Exception ex) when (ex is FormatException || ex is InvalidCastException || ex is OverflowException)
            {
                return false;
            }
        }
    }
}
