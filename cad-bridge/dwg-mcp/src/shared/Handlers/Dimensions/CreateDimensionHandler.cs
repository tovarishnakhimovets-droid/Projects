using System;
using System.Collections.Generic;
using System.Text.Json;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;
using Bimwright.Dwg.Plugin.Dimensions;
using Bimwright.Dwg.Plugin.Drawing;
using Bimwright.Dwg.Plugin.EntityBatch;
using Newtonsoft.Json.Linq;

namespace Bimwright.Dwg.Plugin.Handlers
{
    public sealed class CreateDimensionHandler : IAcadCommand
    {
        public string Name => "create_dimension";
        public string Description => "Preview or create native dimensions and chains in the current space.";
        public CommandSchema Schema => CommandSchemas.CreateDimension;

        public CommandResult Execute(Document doc, JToken parameters)
        {
            try
            {
                var input = JsonSerializer.Deserialize<DimensionBatchInput>(
                    parameters.ToString(Newtonsoft.Json.Formatting.None));
                if (input == null || doc == null) return CommandResult.Fail("request and active document required");
                return Create(doc, input);
            }
            catch (Exception ex)
            {
                return CommandResult.Fail("dimension creation failed: " + ErrorSanitizer.Sanitize(ex.Message));
            }
        }

        private sealed record Target(DimensionStep Step, LayerTableRecord Layer, DimStyleTableRecord Style,
            RadialDimensionTarget Radial);

        private static CommandResult Create(Document doc, DimensionBatchInput input)
        {
            var steps = input.Plan();
            var db = doc.Database;
            CheckDocument(doc, input);
            using (var tx = input.dry_run
                ? (Transaction)db.TransactionManager.StartOpenCloseTransaction()
                : db.TransactionManager.StartTransaction())
            {
                var owner = (BlockTableRecord)tx.GetObject(db.CurrentSpaceId, OpenMode.ForRead);
                if (!owner.IsLayout || owner.IsDependent || owner.IsFromExternalReference || owner.IsFromOverlayReference ||
                    owner.Name != input.expected_space_record)
                    return CommandResult.Fail("current space changed or is not a local model/layout");
                var layers = (LayerTable)tx.GetObject(db.LayerTableId, OpenMode.ForRead);
                var targets = new List<Target>(steps.Count);
                foreach (var step in steps)
                {
                    var spec = step.Spec;
                    if (spec.layer != null && !layers.Has(spec.layer))
                        return CommandResult.Fail("layer not found: " + spec.layer);
                    var layerId = spec.layer == null ? db.Clayer : layers[spec.layer];
                    var layer = (LayerTableRecord)tx.GetObject(layerId, OpenMode.ForRead);
                    if (layer.IsLocked || layer.IsDependent || layer.IsErased)
                        return CommandResult.Fail("locked or dependent layer: " + layer.Name);
                    if (!DimensionStyleResolver.TryResolve(db, tx, spec.style_name, spec.style_name != null,
                        out var styleId, out var error))
                        return CommandResult.Fail(error);
                    var style = (DimStyleTableRecord)tx.GetObject(styleId, OpenMode.ForRead);
                    if (style.IsDependent || style.IsErased)
                        return CommandResult.Fail("dimension style must be local: " + style.Name);
                    var radial = DimensionTargetResolver.ResolveForStep(db, tx, step);
                    targets.Add(new Target(step, layer, style, radial));
                }

                var results = new List<object>(targets.Count);
                if (!input.dry_run)
                {
                    CheckDocument(doc, input);
                    if (db.CurrentSpaceId != owner.ObjectId) return CommandResult.Fail("current space changed");
                    owner.UpgradeOpen();
                }
                foreach (var target in targets)
                {
                    var step = target.Step;
                    var dimension = input.dry_run ? null : Append(db, tx, owner, target);
                    results.Add(new
                    {
                        index = step.Index, segment = step.Segment, type = step.Spec.type,
                        layer = target.Layer.Name, style_name = target.Style.Name,
                        handle = dimension?.Handle.ToString(),
                        measurement = dimension?.Measurement,
                        measurement_unit = step.Spec.type == "angular" ? "radians" : "drawing_units"
                    });
                }
                if (!input.dry_run)
                {
                    CheckDocument(doc, input);
                    try { tx.Commit(); }
                    catch (Exception ex)
                    {
                        throw new InvalidOperationException("commit outcome uncertain, inspect DWG before retrying: " + ex.Message, ex);
                    }
                }
                return CommandResult.Success(new
                {
                    document_path = input.expected_document, fingerprint = input.expected_fingerprint,
                    space_record = input.expected_space_record, input.dry_run, committed = !input.dry_run,
                    atomic = true, saved = false, count = results.Count, dimensions = results
                });
            }
        }

        private static Dimension Append(Database db, Transaction tx, BlockTableRecord owner, Target target)
        {
            var dimension = DimensionEntityFactory.Create(target.Step, target.Style.ObjectId, target.Radial);
            try
            {
                dimension.SetDatabaseDefaults(db);
                dimension.DimensionStyle = target.Style.ObjectId;
                dimension.LayerId = target.Layer.ObjectId;
                owner.AppendEntity(dimension);
                tx.AddNewlyCreatedDBObject(dimension, true);
            }
            catch
            {
                dimension.Dispose();
                throw;
            }
            dimension.RecomputeDimensionBlock(true);
            if (dimension.OwnerId != owner.ObjectId || dimension.LayerId != target.Layer.ObjectId ||
                dimension.DimensionStyle != target.Style.ObjectId || dimension.IsErased ||
                !double.IsFinite(dimension.Measurement) || dimension.Measurement <= 0)
                throw new InvalidOperationException($"invalid dimension readback at item {target.Step.Index}, segment {target.Step.Segment}");
            return dimension;
        }

        private static void CheckDocument(Document doc, DimensionBatchInput input)
        {
            var error = DocumentGuard.Validate(doc, input.expected_document, input.expected_fingerprint);
            if (error != null) throw new InvalidOperationException(error);
            if (doc.IsReadOnly || !doc.Editor.IsQuiescent)
                throw new InvalidOperationException("an idle, writable active drawing is required");
            var undoError = EntityBatchInput.ValidateUndoState(doc.Database.UndoRecording,
                Convert.ToInt32(Application.GetSystemVariable("UNDOCTL")));
            if (undoError != null) throw new InvalidOperationException(undoError);
        }
    }
}
