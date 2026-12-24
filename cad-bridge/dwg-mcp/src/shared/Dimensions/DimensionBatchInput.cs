using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Text.Json.Serialization;
using Bimwright.Dwg.Plugin.Cad;
using Bimwright.Dwg.Plugin.Drawing;

namespace Bimwright.Dwg.Plugin.Dimensions
{
    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    public sealed class DimensionSpec
    {
        [JsonRequired, Description("linear, aligned, angular, radius or diameter.")]
        public string type { get; set; }
        [JsonRequired, Description("WCS position of the dimension line or angular arc. For radius/diameter use a point outside the source, in the desired direction.")]
        public double[] dimension_line_point { get; set; }
        [Description("Linear/aligned: two points or an ordered chain, one dimension per adjacent pair. Angular: [vertex, first ray point, second ray point].")]
        public double[][] points { get; set; }
        [Description("Linear only. Axis in degrees counterclockwise from WCS X, default 0, vertical 90.")]
        public double? rotation { get; set; }
        [Description("Radius/diameter only. Handle of a circle or arc in the current space.")]
        public string entity_handle { get; set; }
        [Description("Existing local dimension style. Omit for current DIMSTYLE.")]
        public string style_name { get; set; }
        [Description("Existing unlocked local layer. Omit for current layer.")]
        public string layer { get; set; }
    }

    internal sealed class DimensionBatchInput
    {
        private const int MaxDimensions = 200;
        [JsonRequired] public string expected_document { get; set; }
        [JsonRequired] public string expected_fingerprint { get; set; }
        [JsonRequired] public string expected_space_record { get; set; }
        [JsonRequired] public DimensionSpec[] dimensions { get; set; }
        public bool dry_run { get; set; } = true;

        internal List<DimensionStep> Plan()
        {
            if (DrawingIdentityPolicy.NormalizeDwgPath(expected_document) == null)
                throw new ArgumentException("expected_document must be a full DWG path");
            if (!Guid.TryParse(expected_fingerprint, out var guid) || guid == Guid.Empty)
                throw new ArgumentException("expected_fingerprint must be a nonempty GUID");
            if (string.IsNullOrWhiteSpace(expected_space_record))
                throw new ArgumentException("expected_space_record must match current_space_record");
            if (dimensions == null || dimensions.Length < 1 || dimensions.Length > MaxDimensions)
                throw new ArgumentException("provide 1-200 dimension requests");

            var plan = new List<DimensionStep>();
            for (int i = 0; i < dimensions.Length; i++)
            {
                try { Expand(dimensions[i], i, plan); }
                catch (ArgumentException ex) { throw new ArgumentException($"dimensions[{i}]: {ex.Message}", ex); }
            }
            return plan;
        }

        private static void Expand(DimensionSpec spec, int index, List<DimensionStep> plan)
        {
            if (spec == null) throw new ArgumentException("expected a dimension object");
            CheckName(spec.layer, "layer");
            CheckName(spec.style_name, "style_name");
            var line = Point(spec.dimension_line_point);
            if (spec.rotation.HasValue && (spec.type != "linear" || !double.IsFinite(spec.rotation.Value) ||
                Math.Abs(spec.rotation.Value) > 360))
                throw new ArgumentException("rotation must be within -360 to 360 degrees for linear dimensions only");
            if (plan.Count >= MaxDimensions) throw new ArgumentException("maximum 200 dimensions after chain expansion");

            if (spec.type == "radius" || spec.type == "diameter")
            {
                if (spec.points != null || !CadWire.TryParseHandleValue(spec.entity_handle, out var handle, out _) || handle <= 0)
                    throw new ArgumentException("radius/diameter require a circle or arc handle and no points");
                plan.Add(new DimensionStep(spec, index, 0, line));
                return;
            }

            if (spec.type != "linear" && spec.type != "aligned" && spec.type != "angular")
                throw new ArgumentException("unknown dimension type");
            if (spec.entity_handle != null) throw new ArgumentException("entity_handle is only for radius or diameter");
            if (spec.points == null || spec.points.Length < 2 || spec.points.Length > MaxDimensions + 1)
                throw new ArgumentException("provide 2-201 points");
            var points = spec.points.Select(Point).ToArray();
            if (points.Any(p => p.Z != line.Z)) throw new ArgumentException("all points must share one WCS elevation");
            if (spec.type == "angular")
            {
                if (points.Length != 3) throw new ArgumentException("angular requires vertex and two ray points");
                CheckAngle(points[0], points[1], points[2], line);
                plan.Add(new DimensionStep(spec, index, 0, line, points[1], points[2], points[0]));
                return;
            }

            if (plan.Count + points.Length - 1 > MaxDimensions)
                throw new ArgumentException("maximum 200 dimensions after chain expansion");
            for (int i = 1; i < points.Length; i++)
            {
                var start = points[i - 1];
                var end = points[i];
                if (!DimensionRequestValidator.TryValidateTwoPointDimension(spec.type, start, end, out var error))
                    throw new ArgumentException(error);
                if (spec.type == "linear" && !DimensionRequestValidator.TryValidateLinearProjectedDistance(
                    start, end, spec.rotation ?? 0, out error))
                    throw new ArgumentException(error);
                plan.Add(new DimensionStep(spec, index, i - 1, line, start, end));
            }
        }

        private static void CheckAngle(CadPointInput vertex, CadPointInput a, CadPointInput b, CadPointInput arc)
        {
            foreach (var point in new[] { a, b, arc })
                if (!DimensionRequestValidator.TryValidateTwoPointDimension("angular", vertex, point, out var error))
                    throw new ArgumentException(error);
            var first = DimensionRequestValidator.AngleRadians(vertex, a);
            var second = DimensionRequestValidator.AngleRadians(vertex, b);
            var direction = DimensionRequestValidator.AngleRadians(vertex, arc);
            if (Math.Abs(Math.Sin(first - second)) < 1e-10 ||
                Math.Cos(first - direction) >= 1 || Math.Cos(second - direction) >= 1)
                throw new ArgumentException("angular rays must be non-collinear and the arc point must be between rays");
        }

        private static CadPointInput Point(double[] p)
        {
            if (p == null || (p.Length != 2 && p.Length != 3) || p.Any(v => !double.IsFinite(v) || Math.Abs(v) > 1e12))
                throw new ArgumentException("expected a finite WCS point [x,y] or [x,y,z] within +/-1e12");
            return new CadPointInput(p[0], p[1], p.Length == 3 ? p[2] : 0);
        }

        private static void CheckName(string name, string field)
        {
            if (name != null && (string.IsNullOrWhiteSpace(name) || name.Length > 255 || name.Any(char.IsControl)))
                throw new ArgumentException(field + " must be a valid symbol name");
        }
    }

    internal sealed record DimensionStep(DimensionSpec Spec, int Index, int Segment, CadPointInput LinePoint,
        CadPointInput Start = default, CadPointInput End = default, CadPointInput Vertex = default);
}
