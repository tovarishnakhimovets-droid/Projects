// Modified by the CAD team (2026-10-07); see patches/ and docs/IMPORT_MANIFEST.json in cad-bridge.
using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace Bimwright.Dwg.Plugin
{
    public sealed class CommandSchema
    {
        public static readonly CommandSchema Empty = new CommandSchema(false, false, Array.Empty<SchemaProperty>());

        public CommandSchema(bool requireObjectRoot, bool allowArrayRoot, IEnumerable<SchemaProperty> properties)
        {
            RequireObjectRoot = requireObjectRoot;
            AllowArrayRoot = allowArrayRoot;
            Properties = properties?.ToArray() ?? Array.Empty<SchemaProperty>();
        }

        public bool RequireObjectRoot { get; }
        public bool AllowArrayRoot { get; }
        public IReadOnlyList<SchemaProperty> Properties { get; }

        public static CommandSchema Object(params SchemaProperty[] properties)
            => new CommandSchema(true, false, properties);

        public CommandSchema WithArrayRoot()
            => new CommandSchema(RequireObjectRoot, true, Properties);
    }

    public sealed class SchemaProperty
    {
        private SchemaProperty(string name, bool required, bool requireNonWhiteSpace, JTokenType[] acceptedTypes)
        {
            Name = name;
            IsRequired = required;
            RequireNonWhiteSpace = requireNonWhiteSpace;
            AcceptedTypes = acceptedTypes ?? Array.Empty<JTokenType>();
        }

        public string Name { get; }
        public bool IsRequired { get; }
        public bool RequireNonWhiteSpace { get; }
        public IReadOnlyList<JTokenType> AcceptedTypes { get; }

        public static SchemaProperty Required(string name, params JTokenType[] acceptedTypes)
            => new SchemaProperty(name, true, false, acceptedTypes);

        public static SchemaProperty RequiredNonEmptyString(string name)
            => new SchemaProperty(name, true, true, new[] { JTokenType.String });

        public static SchemaProperty Optional(string name, params JTokenType[] acceptedTypes)
            => new SchemaProperty(name, false, false, acceptedTypes);
    }

    public sealed class SchemaValidationResult
    {
        private SchemaValidationResult(bool ok, string error)
        {
            Ok = ok;
            Error = error;
        }

        public bool Ok { get; }
        public string Error { get; }

        public static SchemaValidationResult Success()
            => new SchemaValidationResult(true, null);

        public static SchemaValidationResult Fail(string error)
            => new SchemaValidationResult(false, error);
    }

    public static class SchemaValidator
    {
        public static SchemaValidationResult Validate(string commandName, JToken parameters, CommandSchema schema)
        {
            schema = schema ?? CommandSchema.Empty;
            if ((parameters == null || parameters.Type == JTokenType.Null) && schema.Properties.All(p => !p.IsRequired))
            {
                return SchemaValidationResult.Success();
            }

            if (schema.AllowArrayRoot && parameters?.Type == JTokenType.Array)
            {
                return SchemaValidationResult.Success();
            }

            JObject obj = null;
            if (schema.RequireObjectRoot || schema.Properties.Count > 0)
            {
                obj = parameters as JObject;
                if (obj == null)
                {
                    return SchemaValidationResult.Fail($"{commandName} params must be an object");
                }
            }

            if (obj == null)
            {
                return SchemaValidationResult.Success();
            }

            foreach (var property in schema.Properties)
            {
                var token = obj[property.Name];
                if (token == null || token.Type == JTokenType.Null)
                {
                    if (property.IsRequired)
                    {
                        return SchemaValidationResult.Fail($"{commandName} params missing required field '{property.Name}'");
                    }
                    continue;
                }

                if (property.AcceptedTypes.Count > 0 && !property.AcceptedTypes.Contains(token.Type))
                {
                    return SchemaValidationResult.Fail(
                        $"{commandName} field '{property.Name}' must be {DescribeTypes(property.AcceptedTypes)}");
                }

                if (property.RequireNonWhiteSpace &&
                    token.Type == JTokenType.String &&
                    string.IsNullOrWhiteSpace(token.Value<string>()))
                {
                    return SchemaValidationResult.Fail(
                        $"{commandName} field '{property.Name}' must be a non-empty string");
                }
            }

            return SchemaValidationResult.Success();
        }

        private static string DescribeTypes(IReadOnlyList<JTokenType> types)
            => string.Join(" or ", types.Select(DescribeType));

        private static string DescribeType(JTokenType type)
        {
            switch (type)
            {
                case JTokenType.Array: return "array";
                case JTokenType.Boolean: return "boolean";
                case JTokenType.Float:
                case JTokenType.Integer: return "number";
                case JTokenType.Object: return "object";
                case JTokenType.String: return "string";
                default: return type.ToString().ToLowerInvariant();
            }
        }
    }

    public static class CommandSchemas
    {
        public static readonly CommandSchema PlanHatchClip = CommandSchema.Object(
            SchemaProperty.RequiredNonEmptyString("expected_document"), SchemaProperty.RequiredNonEmptyString("expected_fingerprint"),
            SchemaProperty.Required("hatch_handles", JTokenType.Array), SchemaProperty.Required("boundary_handles", JTokenType.Array),
            SchemaProperty.Optional("operation", JTokenType.String));
        public static readonly CommandSchema ClipHatches = CommandSchema.Object(
            SchemaProperty.RequiredNonEmptyString("expected_document"), SchemaProperty.RequiredNonEmptyString("expected_fingerprint"),
            SchemaProperty.Required("hatch_handles", JTokenType.Array), SchemaProperty.Required("boundary_handles", JTokenType.Array),
            SchemaProperty.RequiredNonEmptyString("expected_session"), SchemaProperty.RequiredNonEmptyString("expected_plan_hash"),
            SchemaProperty.Optional("dry_run", JTokenType.Boolean), SchemaProperty.Optional("operation", JTokenType.String));
        public static readonly CommandSchema GetDrawingInfo = CommandSchema.Empty;

        public static readonly CommandSchema OpenDocument = CommandSchema.Object(
            SchemaProperty.RequiredNonEmptyString("document_path"),
            SchemaProperty.Optional("read_only", JTokenType.Boolean));

        public static readonly CommandSchema ActivateDocument = CommandSchema.Object(
            SchemaProperty.RequiredNonEmptyString("document_id"));

        public static readonly CommandSchema ListXrefs = CommandSchema.Object(
            SchemaProperty.Optional("expected_document", JTokenType.String),
            SchemaProperty.Optional("expected_fingerprint", JTokenType.String),
            SchemaProperty.Optional("max_xrefs", JTokenType.Integer),
            SchemaProperty.Optional("max_entities", JTokenType.Integer));

        public static readonly CommandSchema BindCurrentXref = CommandSchema.Object(
            SchemaProperty.RequiredNonEmptyString("expected_document"),
            SchemaProperty.RequiredNonEmptyString("expected_fingerprint"),
            SchemaProperty.Required("expected_xref", JTokenType.Object),
            SchemaProperty.Optional("dry_run", JTokenType.Boolean));

        public static readonly CommandSchema ManageXrefs = CommandSchema.Object(
            SchemaProperty.RequiredNonEmptyString("expected_document"),
            SchemaProperty.RequiredNonEmptyString("expected_fingerprint"),
            SchemaProperty.RequiredNonEmptyString("action"),
            SchemaProperty.Required("expected_xref", JTokenType.Object),
            SchemaProperty.Optional("dry_run", JTokenType.Boolean));

        public static readonly CommandSchema PlanBlockExplode = CommandSchema.Object(
            SchemaProperty.RequiredNonEmptyString("expected_document"),
            SchemaProperty.RequiredNonEmptyString("expected_fingerprint"),
            SchemaProperty.Required("handles", JTokenType.Array),
            SchemaProperty.Optional("max_entities", JTokenType.Integer));

        public static readonly CommandSchema ExplodeBlocks = CommandSchema.Object(
            SchemaProperty.RequiredNonEmptyString("expected_document"),
            SchemaProperty.RequiredNonEmptyString("expected_fingerprint"),
            SchemaProperty.RequiredNonEmptyString("expected_session"),
            SchemaProperty.Required("expected_revision", JTokenType.Integer),
            SchemaProperty.Required("expected_snapshots", JTokenType.Array),
            SchemaProperty.Optional("max_entities", JTokenType.Integer),
            SchemaProperty.Optional("dry_run", JTokenType.Boolean));

        public static readonly CommandSchema InspectBlock = CommandSchema.Object(
            SchemaProperty.RequiredNonEmptyString("handle"),
            SchemaProperty.Optional("expected_document", JTokenType.String),
            SchemaProperty.Optional("expected_fingerprint", JTokenType.String),
            SchemaProperty.Optional("include_definition", JTokenType.Boolean),
            SchemaProperty.Optional("max_entities", JTokenType.Integer),
            SchemaProperty.Optional("max_metadata_objects", JTokenType.Integer));

        public static readonly CommandSchema GetEntityProperties = CommandSchema.Object(
            SchemaProperty.Required("handles", JTokenType.Array),
            SchemaProperty.Optional("include_geometry", JTokenType.Boolean));

        public static readonly CommandSchema ListLayers = CommandSchema.Empty;

        // Text-style queries (shared MCP/native validation is in ListTextStylesInput).
        public static readonly CommandSchema ListTextStyles = CommandSchema.Object(
            SchemaProperty.Optional("limit", JTokenType.Integer));

        public static readonly CommandSchema QueryEntities = CommandSchema.Object(
            SchemaProperty.Optional("entity_type", JTokenType.String),
            SchemaProperty.Optional("layer", JTokenType.String),
            SchemaProperty.Optional("color_index", JTokenType.Integer),
            SchemaProperty.Optional("limit", JTokenType.Integer),
            SchemaProperty.Optional("include_geometry", JTokenType.Boolean));

        public static readonly CommandSchema CountEntities = CommandSchema.Object(
            SchemaProperty.Optional("entity_type", JTokenType.String),
            SchemaProperty.Optional("layer", JTokenType.String),
            SchemaProperty.Optional("color_index", JTokenType.Integer));

        public static readonly CommandSchema SelectByLayer = CommandSchema.Object(
            SchemaProperty.RequiredNonEmptyString("layer"),
            SchemaProperty.Optional("entity_type", JTokenType.String),
            SchemaProperty.Optional("color_index", JTokenType.Integer),
            SchemaProperty.Optional("limit", JTokenType.Integer));

        public static readonly CommandSchema SelectByType = CommandSchema.Object(
            SchemaProperty.RequiredNonEmptyString("entity_type"),
            SchemaProperty.Optional("layer", JTokenType.String),
            SchemaProperty.Optional("color_index", JTokenType.Integer),
            SchemaProperty.Optional("limit", JTokenType.Integer));

        public static readonly CommandSchema CreateLayer = CommandSchema.Object(
            SchemaProperty.Required("name", JTokenType.String),
            SchemaProperty.Optional("color_index", JTokenType.Integer));

        public static readonly CommandSchema CreateLine = CommandSchema.Object(
            SchemaProperty.Required("start", JTokenType.Object),
            SchemaProperty.Required("end", JTokenType.Object),
            SchemaProperty.Optional("layer", JTokenType.String),
            SchemaProperty.Optional("color_index", JTokenType.Integer));

        public static readonly CommandSchema CreateCircle = CommandSchema.Object(
            SchemaProperty.Required("center", JTokenType.Object),
            SchemaProperty.Required("radius", JTokenType.Float, JTokenType.Integer),
            SchemaProperty.Optional("layer", JTokenType.String),
            SchemaProperty.Optional("color_index", JTokenType.Integer));

        public static readonly CommandSchema CreatePoint = CommandSchema.Object(
            SchemaProperty.Required("point", JTokenType.Object),
            SchemaProperty.Optional("layer", JTokenType.String),
            SchemaProperty.Optional("color_index", JTokenType.Integer));

        public static readonly CommandSchema CreatePolyline = CommandSchema.Object(
            SchemaProperty.Required("points", JTokenType.Array),
            SchemaProperty.Optional("closed", JTokenType.Boolean),
            SchemaProperty.Optional("layer", JTokenType.String),
            SchemaProperty.Optional("color_index", JTokenType.Integer));

        public static readonly CommandSchema CreateRectangle = CommandSchema.Object(
            SchemaProperty.Required("corner1", JTokenType.Object),
            SchemaProperty.Required("corner2", JTokenType.Object),
            SchemaProperty.Optional("layer", JTokenType.String),
            SchemaProperty.Optional("color_index", JTokenType.Integer));

        public static readonly CommandSchema CreateArc = CommandSchema.Object(
            SchemaProperty.Required("center", JTokenType.Object),
            SchemaProperty.Required("radius", JTokenType.Float, JTokenType.Integer),
            SchemaProperty.Required("start_angle", JTokenType.Float, JTokenType.Integer),
            SchemaProperty.Required("end_angle", JTokenType.Float, JTokenType.Integer),
            SchemaProperty.Optional("layer", JTokenType.String),
            SchemaProperty.Optional("color_index", JTokenType.Integer));

        public static readonly CommandSchema CreateEllipse = CommandSchema.Object(
            SchemaProperty.Required("center", JTokenType.Object),
            SchemaProperty.Required("major_radius", JTokenType.Float, JTokenType.Integer),
            SchemaProperty.Required("minor_radius", JTokenType.Float, JTokenType.Integer),
            SchemaProperty.Required("rotation", JTokenType.Float, JTokenType.Integer),
            SchemaProperty.Optional("layer", JTokenType.String),
            SchemaProperty.Optional("color_index", JTokenType.Integer));

        public static readonly CommandSchema CreateDimension = CommandSchema.Object(
            SchemaProperty.RequiredNonEmptyString("expected_document"),
            SchemaProperty.RequiredNonEmptyString("expected_fingerprint"),
            SchemaProperty.RequiredNonEmptyString("expected_space_record"),
            SchemaProperty.Required("dimensions", JTokenType.Array),
            SchemaProperty.Optional("dry_run", JTokenType.Boolean));

        public static readonly CommandSchema CreateEntities = CommandSchema.Object(
            SchemaProperty.RequiredNonEmptyString("expected_document"),
            SchemaProperty.RequiredNonEmptyString("expected_fingerprint"),
            SchemaProperty.Required("entities", JTokenType.Array),
            SchemaProperty.Optional("dry_run", JTokenType.Boolean));

        public static readonly CommandSchema EditPolylineVertices = CommandSchema.Object(
            SchemaProperty.RequiredNonEmptyString("expected_document"),
            SchemaProperty.RequiredNonEmptyString("expected_fingerprint"),
            SchemaProperty.Required("changes", JTokenType.Array),
            SchemaProperty.Optional("min_segment_length", JTokenType.Float, JTokenType.Integer),
            SchemaProperty.Optional("dry_run", JTokenType.Boolean));

        public static readonly CommandSchema CreateText = CommandSchema.Object(
            SchemaProperty.Required("text", JTokenType.String),
            SchemaProperty.Required("position", JTokenType.Object),
            SchemaProperty.Optional("height", JTokenType.Float, JTokenType.Integer),
            SchemaProperty.Optional("rotation", JTokenType.Float, JTokenType.Integer),
            SchemaProperty.Optional("text_style", JTokenType.String),
            SchemaProperty.Optional("width_factor", JTokenType.Float, JTokenType.Integer),
            SchemaProperty.Optional("layer", JTokenType.String),
            SchemaProperty.Optional("color_index", JTokenType.Integer));

        public static readonly CommandSchema CreateMText = CommandSchema.Object(
            SchemaProperty.Required("text", JTokenType.String),
            SchemaProperty.Required("location", JTokenType.Object),
            SchemaProperty.Optional("width", JTokenType.Float, JTokenType.Integer),
            SchemaProperty.Optional("height", JTokenType.Float, JTokenType.Integer),
            SchemaProperty.Optional("rotation", JTokenType.Float, JTokenType.Integer),
            SchemaProperty.Optional("text_style", JTokenType.String),
            SchemaProperty.Optional("layer", JTokenType.String),
            SchemaProperty.Optional("color_index", JTokenType.Integer));

        public static readonly CommandSchema RepositionLeaders = CommandSchema.Object(
            SchemaProperty.RequiredNonEmptyString("expected_document"),
            SchemaProperty.RequiredNonEmptyString("expected_fingerprint"),
            SchemaProperty.Required("changes", JTokenType.Array),
            SchemaProperty.Optional("dry_run", JTokenType.Boolean));

        public static readonly CommandSchema SetLeaderFormat = CommandSchema.Object(
            SchemaProperty.RequiredNonEmptyString("expected_document"),
            SchemaProperty.RequiredNonEmptyString("expected_fingerprint"),
            SchemaProperty.Required("changes", JTokenType.Array),
            SchemaProperty.Optional("dry_run", JTokenType.Boolean));

        public static readonly CommandSchema CreateLeader = CommandSchema.Object(
            SchemaProperty.Required("points", JTokenType.Array),
            SchemaProperty.Optional("text", JTokenType.String),
            SchemaProperty.Optional("layer", JTokenType.String),
            SchemaProperty.Optional("color_index", JTokenType.Integer),
            SchemaProperty.Optional("height", JTokenType.Float, JTokenType.Integer),
            SchemaProperty.Optional("arrow_size", JTokenType.Float, JTokenType.Integer),
            SchemaProperty.Optional("text_style", JTokenType.String),
            SchemaProperty.Optional("format", JTokenType.Object),
            SchemaProperty.Optional("text_format", JTokenType.Object));

        public static readonly CommandSchema InsertExcelOle = CommandSchema.Object(
            SchemaProperty.RequiredNonEmptyString("expected_document"),
            SchemaProperty.RequiredNonEmptyString("expected_fingerprint"),
            SchemaProperty.Required("clipboard_sequence", JTokenType.Integer),
            SchemaProperty.RequiredNonEmptyString("clipboard_owner"),
            SchemaProperty.Required("excel_pid", JTokenType.Integer),
            SchemaProperty.Required("insertion_point", JTokenType.Array),
            SchemaProperty.Required("max_width", JTokenType.Float, JTokenType.Integer),
            SchemaProperty.Required("max_height", JTokenType.Float, JTokenType.Integer),
            SchemaProperty.Optional("layer", JTokenType.String),
            SchemaProperty.Optional("dry_run", JTokenType.Boolean));

        public static readonly CommandSchema GetExcelOleStatus = CommandSchema.Object(
            SchemaProperty.RequiredNonEmptyString("job_id"));

        public static readonly CommandSchema ReadTable = CommandSchema.Object(
            SchemaProperty.RequiredNonEmptyString("expected_document"),
            SchemaProperty.RequiredNonEmptyString("expected_fingerprint"),
            SchemaProperty.RequiredNonEmptyString("handle"),
            SchemaProperty.Optional("range", JTokenType.Object));

        public static readonly CommandSchema WriteTableCells = CommandSchema.Object(
            SchemaProperty.RequiredNonEmptyString("expected_document"),
            SchemaProperty.RequiredNonEmptyString("expected_fingerprint"),
            SchemaProperty.RequiredNonEmptyString("handle"),
            SchemaProperty.Required("changes", JTokenType.Array),
            SchemaProperty.Optional("dry_run", JTokenType.Boolean));

        public static readonly CommandSchema ChangeLayer = CommandSchema.Object(
            SchemaProperty.Required("handles", JTokenType.Array),
            SchemaProperty.Required("layer", JTokenType.String),
            SchemaProperty.Optional("create_layer", JTokenType.Boolean),
            SchemaProperty.Optional("color_index", JTokenType.Integer));

        public static readonly CommandSchema ChangeColor = CommandSchema.Object(
            SchemaProperty.Required("handles", JTokenType.Array),
            SchemaProperty.Required("color_index", JTokenType.Integer));

        public static readonly CommandSchema SetTextStyle = CommandSchema.Object(
            SchemaProperty.Required("handles", JTokenType.Array),
            SchemaProperty.RequiredNonEmptyString("text_style"));

        public static readonly CommandSchema MatchProperties = CommandSchema.Object(
            SchemaProperty.RequiredNonEmptyString("source_handle"),
            SchemaProperty.Required("target_handles", JTokenType.Array),
            SchemaProperty.Required("properties", JTokenType.Array));

        public static readonly CommandSchema SetLineweight = CommandSchema.Object(
            SchemaProperty.Required("handles", JTokenType.Array),
            SchemaProperty.Optional("lineweight_mm", JTokenType.Float, JTokenType.Integer),
            SchemaProperty.Optional("mode", JTokenType.String));

        public static readonly CommandSchema SetLayerLineweight = CommandSchema.Object(
            SchemaProperty.Required("layers", JTokenType.Array),
            SchemaProperty.Required("lineweight_mm", JTokenType.Float, JTokenType.Integer));

        public static readonly CommandSchema SetLayerFrozen = CommandSchema.Object(
            SchemaProperty.RequiredNonEmptyString("expected_document"),
            SchemaProperty.RequiredNonEmptyString("expected_fingerprint"),
            SchemaProperty.Required("changes", JTokenType.Array),
            SchemaProperty.Optional("dry_run", JTokenType.Boolean));

        public static readonly CommandSchema CreateHatch = CommandSchema.Object(
            SchemaProperty.RequiredNonEmptyString("boundary_handle"),
            SchemaProperty.Optional("layer", JTokenType.String),
            SchemaProperty.Optional("color_index", JTokenType.Integer),
            SchemaProperty.Optional("color_rgb", JTokenType.Array),
            SchemaProperty.Optional("associative", JTokenType.Boolean),
            SchemaProperty.Optional("draw_order", JTokenType.String),
            SchemaProperty.Optional("pattern_name", JTokenType.String),
            SchemaProperty.Optional("pattern_scale", JTokenType.Float, JTokenType.Integer),
            SchemaProperty.Optional("angle_degrees", JTokenType.Float, JTokenType.Integer),
            SchemaProperty.Optional("origin", JTokenType.Array),
            SchemaProperty.Optional("expected_document", JTokenType.String),
            SchemaProperty.Optional("expected_fingerprint", JTokenType.String),
            SchemaProperty.Optional("dry_run", JTokenType.Boolean));

        public static readonly CommandSchema MoveEntities = CommandSchema.Object(
            SchemaProperty.Required("handles", JTokenType.Array),
            SchemaProperty.Required("vector", JTokenType.Object));

        public static readonly CommandSchema RotateEntities = CommandSchema.Object(
            SchemaProperty.Required("handles", JTokenType.Array),
            SchemaProperty.Required("basePoint", JTokenType.Object),
            SchemaProperty.Required("angleDegrees", JTokenType.Float, JTokenType.Integer));

        public static readonly CommandSchema ScaleEntities = CommandSchema.Object(
            SchemaProperty.Required("handles", JTokenType.Array),
            SchemaProperty.Required("basePoint", JTokenType.Object),
            SchemaProperty.Required("scale", JTokenType.Float, JTokenType.Integer));

        public static readonly CommandSchema CopyEntities = CommandSchema.Object(
            SchemaProperty.Required("handles", JTokenType.Array),
            SchemaProperty.Required("vector", JTokenType.Object));

        public static readonly CommandSchema CopyBetweenDocuments = CommandSchema.Object(
            SchemaProperty.RequiredNonEmptyString("source_document_id"),
            SchemaProperty.RequiredNonEmptyString("source_fingerprint"),
            SchemaProperty.RequiredNonEmptyString("target_document_id"),
            SchemaProperty.RequiredNonEmptyString("target_fingerprint"),
            SchemaProperty.Required("handles", JTokenType.Array),
            SchemaProperty.RequiredNonEmptyString("target_layout"),
            SchemaProperty.Required("base_point", JTokenType.Object),
            SchemaProperty.Required("insertion_point", JTokenType.Object),
            SchemaProperty.Required("scale", JTokenType.Float, JTokenType.Integer),
            SchemaProperty.Optional("dry_run", JTokenType.Boolean));

        public static readonly CommandSchema EraseEntities = CommandSchema.Object(
            SchemaProperty.Required("handles", JTokenType.Array));

        public static readonly CommandSchema OffsetEntities = CommandSchema.Object(
            SchemaProperty.Required("handles", JTokenType.Array),
            SchemaProperty.Required("distance", JTokenType.Float, JTokenType.Integer));

        public static readonly CommandSchema GetSelectedTexts = CommandSchema.Object(
            SchemaProperty.Optional("grouping_strength", JTokenType.String),
            SchemaProperty.Optional("include_entities", JTokenType.Boolean));

        public static readonly CommandSchema GetSelection = CommandSchema.Object(
            SchemaProperty.Optional("max_entities", JTokenType.Integer),
            SchemaProperty.Optional("include_geometry", JTokenType.Boolean));

        public static readonly CommandSchema ListBlocks = CommandSchema.Empty;

        public static readonly CommandSchema GetBlockAttributes = CommandSchema.Object(
            SchemaProperty.Required("handle", JTokenType.String));

        public static readonly CommandSchema InsertBlock = CommandSchema.Object(
            SchemaProperty.Required("block_name", JTokenType.String),
            SchemaProperty.Required("insertion_point", JTokenType.Object),
            SchemaProperty.Optional("block_path", JTokenType.String),
            SchemaProperty.Optional("scale", JTokenType.Float, JTokenType.Integer),
            SchemaProperty.Optional("rotation", JTokenType.Float, JTokenType.Integer),
            SchemaProperty.Optional("attributes", JTokenType.Object));

        public static readonly CommandSchema SetBlockAttributes = CommandSchema.Object(
            SchemaProperty.Required("handle", JTokenType.String),
            SchemaProperty.Required("attributes", JTokenType.Object),
            SchemaProperty.Optional("strict_tags", JTokenType.Boolean));

        public static readonly CommandSchema ExplodeBlock = CommandSchema.Object(
            SchemaProperty.Required("handle", JTokenType.String));

        public static readonly CommandSchema CreateLinearDimension = CommandSchema.Object(
            SchemaProperty.Required("start", JTokenType.Object),
            SchemaProperty.Required("end", JTokenType.Object),
            SchemaProperty.Required("dimension_line_point", JTokenType.Object),
            SchemaProperty.Optional("rotation", JTokenType.Float, JTokenType.Integer),
            SchemaProperty.Optional("layer", JTokenType.String),
            SchemaProperty.Optional("style_name", JTokenType.String));

        public static readonly CommandSchema CreateAlignedDimension = CommandSchema.Object(
            SchemaProperty.Required("start", JTokenType.Object),
            SchemaProperty.Required("end", JTokenType.Object),
            SchemaProperty.Required("dimension_line_point", JTokenType.Object),
            SchemaProperty.Optional("layer", JTokenType.String),
            SchemaProperty.Optional("style_name", JTokenType.String));

        public static readonly CommandSchema CreateRadialDimension = CommandSchema.Object(
            SchemaProperty.Required("entity_handle", JTokenType.String),
            SchemaProperty.Required("dimension_line_point", JTokenType.Object),
            SchemaProperty.Optional("layer", JTokenType.String),
            SchemaProperty.Optional("style_name", JTokenType.String));

        public static readonly CommandSchema CreateDiameterDimension = CommandSchema.Object(
            SchemaProperty.Required("entity_handle", JTokenType.String),
            SchemaProperty.Required("dimension_line_point", JTokenType.Object),
            SchemaProperty.Optional("layer", JTokenType.String),
            SchemaProperty.Optional("style_name", JTokenType.String));

        public static readonly CommandSchema UpdateTexts = CommandSchema.Object(
            SchemaProperty.Required("items", JTokenType.Array)).WithArrayRoot();

        public static readonly CommandSchema SendCode = CommandSchema.Object(
            SchemaProperty.Required("code", JTokenType.String));

        public static readonly CommandSchema RunLisp = CommandSchema.Object(
            SchemaProperty.RequiredNonEmptyString("file"),
            SchemaProperty.RequiredNonEmptyString("command"),
            SchemaProperty.RequiredNonEmptyString("expected_sha256"),
            SchemaProperty.RequiredNonEmptyString("expected_document"),
            SchemaProperty.RequiredNonEmptyString("expected_fingerprint"),
            SchemaProperty.Optional("arguments_json", JTokenType.String),
            SchemaProperty.Optional("code", JTokenType.String));

        public static readonly CommandSchema GetLispStatus = CommandSchema.Object(
            SchemaProperty.Optional("job_id", JTokenType.String));

        public static readonly CommandSchema CollapseAndRewrite = CommandSchema.Object(
            SchemaProperty.RequiredNonEmptyString("expected_document"),
            SchemaProperty.RequiredNonEmptyString("expected_fingerprint"),
            SchemaProperty.Required("clusters", JTokenType.Array));

        public static readonly CommandSchema BatchExecute = CommandSchema.Object(
            SchemaProperty.Required("commands", JTokenType.Array));

        public static readonly CommandSchema RunBakedTool = CommandSchema.Object(
            SchemaProperty.Required("name", JTokenType.String),
            SchemaProperty.Optional("params", JTokenType.Object),
            SchemaProperty.Optional("tool_record", JTokenType.Object));

        public static readonly CommandSchema ApplyBake = CommandSchema.Object(
            SchemaProperty.Required("tool_name", JTokenType.String),
            SchemaProperty.Required("source", JTokenType.String),
            SchemaProperty.Optional("handler_tool", JTokenType.String),
            SchemaProperty.Optional("fixed_args", JTokenType.Object),
            SchemaProperty.Optional("sequence", JTokenType.Array),
            SchemaProperty.Optional("params_schema", JTokenType.Object, JTokenType.String),
            SchemaProperty.Optional("source_code", JTokenType.String));

        public static readonly CommandSchema ZoomExtents = CommandSchema.Empty;

        public static readonly CommandSchema ZoomWindow = CommandSchema.Object(
            SchemaProperty.Required("corner1", JTokenType.Object),
            SchemaProperty.Required("corner2", JTokenType.Object));

        public static readonly CommandSchema ZoomToEntity = CommandSchema.Object(
            SchemaProperty.Required("handle", JTokenType.String));

        public static readonly CommandSchema CaptureViewImage = CommandSchema.Object(
            SchemaProperty.Optional("output_path", JTokenType.String),
            SchemaProperty.Optional("pixel_size", JTokenType.Integer),
            SchemaProperty.Optional("image_format", JTokenType.String),
            SchemaProperty.Optional("overwrite_existing", JTokenType.Boolean),
            SchemaProperty.Optional("allow_repo_output", JTokenType.Boolean),
            SchemaProperty.Optional("expected_document_fingerprint", JTokenType.String));

        public static readonly CommandSchema InspectViewRegion = CommandSchema.Object(
            SchemaProperty.RequiredNonEmptyString("source_capture_id"),
            SchemaProperty.Required("region", JTokenType.Object),
            SchemaProperty.Optional("pixel_size", JTokenType.Integer));

        public static readonly CommandSchema RestoreView = CommandSchema.Object(
            SchemaProperty.RequiredNonEmptyString("source_capture_id"),
            SchemaProperty.Optional("pixel_size", JTokenType.Integer));

        public static readonly CommandSchema ExportDxf = CommandSchema.Object(
            SchemaProperty.Required("output_path", JTokenType.String),
            SchemaProperty.Optional("overwrite_existing", JTokenType.Boolean),
            SchemaProperty.Optional("allow_repo_output", JTokenType.Boolean));

        public static readonly CommandSchema GetVariables = CommandSchema.Empty;

        public static readonly CommandSchema GetCrosshairSettings = CommandSchema.Empty;

        public static readonly CommandSchema GetSettings = CommandSchema.Object(
            SchemaProperty.Required("ids", JTokenType.Array));

        public static readonly CommandSchema SetSettings = CommandSchema.Object(
            SchemaProperty.RequiredNonEmptyString("expected_profile"),
            SchemaProperty.Required("changes", JTokenType.Array),
            SchemaProperty.Optional("dry_run", JTokenType.Boolean));

        public static readonly CommandSchema SetCrosshairSettings = CommandSchema.Object(
            SchemaProperty.RequiredNonEmptyString("expected_profile"),
            SchemaProperty.Optional("crosshair_size", JTokenType.Integer),
            SchemaProperty.Optional("model_color_rgb", JTokenType.Array),
            SchemaProperty.Optional("layout_color_rgb", JTokenType.Array),
            SchemaProperty.Optional("dry_run", JTokenType.Boolean));

        public static readonly CommandSchema SetSystemVariable = CommandSchema.Object(
            SchemaProperty.Required("name", JTokenType.String),
            SchemaProperty.Required("value", JTokenType.String, JTokenType.Integer, JTokenType.Float, JTokenType.Boolean));

        public static readonly CommandSchema ListLayouts = CommandSchema.Object(
            SchemaProperty.RequiredNonEmptyString("expected_document"), SchemaProperty.RequiredNonEmptyString("expected_fingerprint"));
        public static readonly CommandSchema GetLayoutEntities = CommandSchema.Object(
            SchemaProperty.RequiredNonEmptyString("expected_document"), SchemaProperty.RequiredNonEmptyString("expected_fingerprint"),
            SchemaProperty.RequiredNonEmptyString("layout_name"), SchemaProperty.Optional("entity_type", JTokenType.String),
            SchemaProperty.Optional("layer", JTokenType.String), SchemaProperty.Optional("limit", JTokenType.Integer),
            SchemaProperty.Optional("include_geometry", JTokenType.Boolean));
        public static readonly CommandSchema SelectLayout = CommandSchema.Object(
            SchemaProperty.RequiredNonEmptyString("expected_document"), SchemaProperty.RequiredNonEmptyString("expected_fingerprint"),
            SchemaProperty.RequiredNonEmptyString("layout_name"), SchemaProperty.RequiredNonEmptyString("expected_current_layout"),
            SchemaProperty.Optional("dry_run", JTokenType.Boolean));
        public static readonly CommandSchema PlotPdf = CommandSchema.Object(
            SchemaProperty.RequiredNonEmptyString("expected_document"), SchemaProperty.RequiredNonEmptyString("expected_fingerprint"),
            SchemaProperty.RequiredNonEmptyString("layout_name"), SchemaProperty.Required("expected_plot_settings", JTokenType.Object),
            SchemaProperty.RequiredNonEmptyString("output_path"), SchemaProperty.Optional("overwrite_existing", JTokenType.Boolean),
            SchemaProperty.Optional("allow_repo_output", JTokenType.Boolean), SchemaProperty.Optional("dry_run", JTokenType.Boolean));

        public static readonly CommandSchema SaveDrawing = CommandSchema.Object(
            SchemaProperty.Optional("output_path", JTokenType.String),
            SchemaProperty.Optional("confirm", JTokenType.Boolean),
            SchemaProperty.Optional("overwrite_existing", JTokenType.Boolean),
            SchemaProperty.Optional("allow_repo_output", JTokenType.Boolean),
            SchemaProperty.Optional("expected_document", JTokenType.String),
            SchemaProperty.Optional("expected_fingerprint", JTokenType.String));

        public static readonly CommandSchema InventoryProxies = CommandSchema.Object(
            SchemaProperty.Optional("scope", JTokenType.String),
            SchemaProperty.Optional("after_handle", JTokenType.String),
            SchemaProperty.Optional("expected_document", JTokenType.String),
            SchemaProperty.Optional("expected_fingerprint", JTokenType.String),
            SchemaProperty.Optional("max_handles", JTokenType.Integer),
            SchemaProperty.Optional("budget_ms", JTokenType.Integer),
            SchemaProperty.Optional("max_results", JTokenType.Integer),
            SchemaProperty.Optional("owner_depth", JTokenType.Integer));

        public static readonly CommandSchema EraseProxyObjects = CommandSchema.Object(
            SchemaProperty.RequiredNonEmptyString("expected_document"),
            SchemaProperty.RequiredNonEmptyString("expected_fingerprint"),
            SchemaProperty.Required("targets", JTokenType.Array),
            SchemaProperty.Optional("dry_run", JTokenType.Boolean));

        public static readonly CommandSchema NodeNetwork = CommandSchema.Object(
            SchemaProperty.RequiredNonEmptyString("expected_document"),
            SchemaProperty.RequiredNonEmptyString("expected_fingerprint"),
            SchemaProperty.Required("sources", JTokenType.Array),
            SchemaProperty.Required("nodes", JTokenType.Array),
            SchemaProperty.Required("snap_tolerance", JTokenType.Integer, JTokenType.Float),
            SchemaProperty.Optional("geometry_tolerance", JTokenType.Integer, JTokenType.Float),
            SchemaProperty.Optional("min_segment_length", JTokenType.Integer, JTokenType.Float),
            SchemaProperty.Optional("dry_run", JTokenType.Boolean));

        public static readonly CommandSchema MoveNetworkEndpoint = CommandSchema.Object(
            SchemaProperty.RequiredNonEmptyString("expected_document"),
            SchemaProperty.RequiredNonEmptyString("expected_fingerprint"),
            SchemaProperty.Required("changes", JTokenType.Array),
            SchemaProperty.Optional("geometry_tolerance", JTokenType.Integer, JTokenType.Float),
            SchemaProperty.Optional("min_segment_length", JTokenType.Integer, JTokenType.Float),
            SchemaProperty.Optional("dry_run", JTokenType.Boolean));

        public static readonly CommandSchema PurgeDrawing = CommandSchema.Object(
            SchemaProperty.Optional("dry_run", JTokenType.Boolean),
            SchemaProperty.Optional("confirm", JTokenType.Boolean));

        public static readonly CommandSchema CreateBlockVariant = CommandSchema.Object(
            SchemaProperty.RequiredNonEmptyString("expected_document"), SchemaProperty.RequiredNonEmptyString("expected_fingerprint"),
            SchemaProperty.RequiredNonEmptyString("new_name"), SchemaProperty.Required("insertion_point", JTokenType.Object),
            SchemaProperty.Required("expected_reference", JTokenType.Object), SchemaProperty.Required("polyline_edits", JTokenType.Array),
            SchemaProperty.Required("attribute_edits", JTokenType.Array), SchemaProperty.Required("mtext_edits", JTokenType.Array),
            SchemaProperty.Required("attribute_values", JTokenType.Object), SchemaProperty.Optional("dry_run", JTokenType.Boolean),
            SchemaProperty.Optional("geometry_tolerance", JTokenType.Float, JTokenType.Integer));
        public static readonly CommandSchema UpdateBlockAngles = CommandSchema.Object(
            SchemaProperty.RequiredNonEmptyString("expected_document"), SchemaProperty.RequiredNonEmptyString("expected_fingerprint"),
            SchemaProperty.RequiredNonEmptyString("handle"), SchemaProperty.RequiredNonEmptyString("expected_name"),
            SchemaProperty.Required("expected_angles", JTokenType.Object), SchemaProperty.Required("new_angles", JTokenType.Object),
            SchemaProperty.Optional("binding", JTokenType.Object), SchemaProperty.Optional("expected_binding", JTokenType.Object), SchemaProperty.Optional("dry_run", JTokenType.Boolean));
    }
}
