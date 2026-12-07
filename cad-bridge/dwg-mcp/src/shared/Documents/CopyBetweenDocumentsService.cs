using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;
using Bimwright.Dwg.Plugin.EntityBatch;
using Newtonsoft.Json.Linq;

namespace Bimwright.Dwg.Plugin.Documents
{
    internal static class CopyBetweenDocumentsService
    {
        private sealed class CopyItem
        {
            public Entity Entity { get; set; }
            public bool Requested { get; set; }
            public List<ObjectId[]> BoundaryLoops { get; } = new List<ObjectId[]>();
        }

        internal static JObject Execute(Document source, Document target, CopyBetweenDocumentsInput input)
        {
            var sourceDb = source.Database;
            var targetDb = target.Database;
            if (!input.DryRun)
            {
                var undoError = EntityBatchInput.ValidateUndoState(targetDb.UndoRecording,
                    Convert.ToInt32(Application.GetSystemVariable("UNDOCTL")));
                Require(undoError == null, undoError);
            }

            var basePoint = new Point3d(input.BasePoint.X, input.BasePoint.Y, input.BasePoint.Z);
            var insertion = new Point3d(input.InsertionPoint.X, input.InsertionPoint.Y, input.InsertionPoint.Z);
            var transform = Matrix3d.Displacement(insertion - basePoint) * Matrix3d.Scaling(input.Scale, basePoint);
            ObjectId targetOwnerId = ObjectId.Null;
            using (var mapping = new IdMapping())
            {
                bool cloneStarted = false;
                bool cloneReturned = false;
                try
                {
                    using (var sourceTx = sourceDb.TransactionManager.StartOpenCloseTransaction())
                    {
                        var items = ReadItems(sourceDb, sourceTx, input);
                        CopyDependencyCheck dependencies;
                        using (var targetRead = targetDb.TransactionManager.StartOpenCloseTransaction())
                        {
                            targetOwnerId = ResolveLayout(targetDb, targetRead, input.TargetLayout).ObjectId;
                            dependencies = new CopyDependencyCheck(sourceDb, targetDb, sourceTx, targetRead);
                            foreach (var item in items)
                                dependencies.Inspect(item.Entity);
                        }

                        var result = new JObject
                        {
                            ["source_document_id"] = input.SourceDocumentId,
                            ["target_document_id"] = input.TargetDocumentId,
                            ["source_fingerprint"] = input.SourceFingerprint.ToString("D"),
                            ["target_fingerprint"] = input.TargetFingerprint.ToString("D"),
                            ["target_layout"] = input.TargetLayout,
                            ["dry_run"] = input.DryRun,
                            ["committed"] = false,
                            ["saved"] = false,
                            ["single_undo_verified"] = false
                        };
                        if (input.DryRun)
                        {
                            result["objects"] = ResultItems(items, null);
                            return result;
                        }

                        // Preflight held tables ForRead. Close those objects before AutoCAD's
                        // native clone opens the affected symbol tables and layout for write.
                        // The caller holds one target document write lock throughout.
                        using (var targetTx = targetDb.TransactionManager.StartTransaction())
                        {
                            var sourceIds = new ObjectIdCollection(items.Select(item => item.Entity.ObjectId).ToArray());
                            cloneStarted = true;
                            sourceDb.WblockCloneObjects(sourceIds, targetOwnerId, mapping, DuplicateRecordCloning.Ignore, false);
                            cloneReturned = true;
                            dependencies.VerifyReusedSymbols(mapping, targetTx);
                            var ids = ReadClonedIds(mapping);
                            TransformItems(items, ids, sourceTx, targetTx, targetOwnerId, transform);
                            result["objects"] = ResultItems(items, ids);
                            result["committed"] = true;
                            result["undo_scope"] = "one target document write lock and one transaction";
                            targetTx.Commit();
                        }
                        return result;
                    }
                }
                catch (Exception ex) when (cloneStarted)
                {
                    string cleanup = CleanupAfterFailure(targetDb, targetOwnerId, mapping, cloneReturned);
                    throw new ArgumentException(ErrorSanitizer.Sanitize(ex.Message) + "; " + cleanup, ex);
                }
            }
        }

        private static void TransformItems(List<CopyItem> items, Dictionary<ObjectId, ObjectId> ids,
            Transaction sourceTx, Transaction targetTx, ObjectId targetOwnerId, Matrix3d transform)
        {
            var copies = new Dictionary<ObjectId, Entity>();
            foreach (var item in items)
            {
                var entity = item.Entity;
                Require(ids.TryGetValue(entity.ObjectId, out var newId),
                    "native cloning did not create an object for " + entity.Handle);
                var copy = targetTx.GetObject(newId, OpenMode.ForWrite) as Entity;
                Require(copy != null && copy.GetType() == entity.GetType() && copy.OwnerId == targetOwnerId,
                    "cloned object has the wrong type or owner for " + entity.Handle);
                copies.Add(entity.ObjectId, copy);
            }

            // Move the hatch and its boundaries with the same WCS transform. The boundary
            // reactors can then reevaluate against the already-translated association IDs.
            foreach (var item in items.OrderByDescending(item => item.Entity is Hatch))
                copies[item.Entity.ObjectId].TransformBy(transform);
            foreach (var item in items)
            {
                var copy = copies[item.Entity.ObjectId];
                if (item.Entity is Hatch sourceHatch)
                    VerifyHatch(item, sourceHatch, (Hatch)copy, ids, transform);
                if (item.Entity is BlockReference sourceBlock)
                    VerifyBlock(sourceBlock, (BlockReference)copy, sourceTx, targetTx, ids, transform);
            }
        }

        private static BlockTableRecord ResolveLayout(Database db, Transaction tx, string requested)
        {
            var layouts = (DBDictionary)tx.GetObject(db.LayoutDictionaryId, OpenMode.ForRead);
            foreach (DBDictionaryEntry entry in layouts)
            {
                var layout = (Layout)tx.GetObject(entry.Value, OpenMode.ForRead);
                if (!string.Equals(layout.LayoutName, requested, StringComparison.Ordinal) &&
                    !(layout.ModelType && string.Equals(requested, "model", StringComparison.OrdinalIgnoreCase)))
                    continue;
                var owner = (BlockTableRecord)tx.GetObject(layout.BlockTableRecordId, OpenMode.ForRead);
                Require(IsLocalLayout(owner), "target layout is not local");
                return owner;
            }
            throw new ArgumentException("target layout not found: " + requested);
        }

        private static List<CopyItem> ReadItems(Database db, Transaction tx, CopyBetweenDocumentsInput input)
        {
            var items = new Dictionary<ObjectId, CopyItem>();
            foreach (long handle in input.HandleValues)
            {
                Require(db.TryGetObjectId(new Handle(handle), out var id), "source handle not found: " + new Handle(handle));
                var entity = ReadEntity(tx, id);
                Require(entity.GetType() == typeof(BlockReference) || entity is Polyline || entity is Polyline2d ||
                    entity is Polyline3d || entity is Hatch,
                    "unsupported source entity: " + entity.Handle + " (" + entity.GetType().Name + ")");
                items.Add(id, new CopyItem { Entity = entity, Requested = true });
            }
            // Autodesk requires IDs in one wblockCloneObjects call to share a source owner.
            Require(items.Values.Select(item => item.Entity.OwnerId).Distinct().Count() == 1,
                "all source objects in this copy must belong to one model or paper layout");

            // Clone linked contours with the hatch in one call so AutoCAD translates persistent IDs.
            foreach (var item in items.Values.ToArray())
            {
                if (!(item.Entity is Hatch hatch) || !hatch.Associative)
                    continue;
                Require(hatch.NumberOfLoops > 0 && hatch.NumberOfLoops <= 256, "unsupported hatch loop count");
                for (int loopIndex = 0; loopIndex < hatch.NumberOfLoops; loopIndex++)
                {
                    using var contourIds = hatch.GetAssociatedObjectIdsAt(loopIndex);
                    Require(contourIds.Count > 0 && contourIds.Count <= 1024,
                        "associative hatch loop must contain between 1 and 1024 source contour objects: " + hatch.Handle);
                    var boundary = contourIds.Cast<ObjectId>().ToArray();
                    foreach (ObjectId boundaryId in boundary)
                    {
                        if (!items.TryGetValue(boundaryId, out var existing))
                        {
                            Require(items.Count < 1024, "copy contains more than 1024 objects including hatch contours");
                            existing = new CopyItem { Entity = ReadEntity(tx, boundaryId) };
                            items.Add(boundaryId, existing);
                        }
                        Require(existing.Entity.OwnerId == hatch.OwnerId &&
                            (existing.Entity is Curve || existing.Entity is Region),
                            "hatch contour must be a native curve or region in the hatch's drawing space");
                    }
                    item.BoundaryLoops.Add(boundary);
                }
            }
            return items.Values.ToList();
        }

        private static Entity ReadEntity(Transaction tx, ObjectId id)
        {
            Require(!id.IsNull && id.IsValid && !id.IsErased && !id.IsEffectivelyErased, "source object is missing or erased");
            var entity = tx.GetObject(id, OpenMode.ForRead) as Entity;
            Require(entity != null && !entity.OwnerId.IsNull &&
                tx.GetObject(entity.OwnerId, OpenMode.ForRead) is BlockTableRecord owner && IsLocalLayout(owner),
                "source object must directly belong to a local model or paper layout: " + id.Handle);
            return entity;
        }

        private static bool IsLocalLayout(BlockTableRecord owner) =>
            owner.IsLayout && !owner.IsDependent && !owner.IsFromExternalReference && !owner.IsFromOverlayReference;

        private static Dictionary<ObjectId, ObjectId> ReadClonedIds(IdMapping mapping)
        {
            var cloned = new Dictionary<ObjectId, ObjectId>();
            foreach (IdPair pair in mapping)
                if (pair.IsCloned && !pair.Value.IsNull)
                    cloned.Add(pair.Key, pair.Value);
            return cloned;
        }

        private static JArray ResultItems(IEnumerable<CopyItem> items, Dictionary<ObjectId, ObjectId> ids)
        {
            var result = new JArray();
            foreach (var item in items)
            {
                var entity = item.Entity;
                result.Add(new JObject
                {
                    ["source_handle"] = entity.Handle.ToString(),
                    ["target_handle"] = ids == null ? null : ids[entity.ObjectId].Handle.ToString(),
                    ["type"] = entity.GetType().Name,
                    ["requested"] = item.Requested
                });
            }
            return result;
        }

        private static void VerifyHatch(CopyItem item, Hatch source, Hatch copy, Dictionary<ObjectId, ObjectId> ids, Matrix3d transform)
        {
            Require(source.NumberOfLoops > 0 && copy.NumberOfLoops == source.NumberOfLoops &&
                copy.Associative == source.Associative, "native clone did not retain the hatch loops or associativity: " + source.Handle);
            for (int i = 0; i < item.BoundaryLoops.Count; i++)
            {
                var expected = new HashSet<ObjectId>(item.BoundaryLoops[i].Select(id => ids[id]));
                using var contourIds = copy.GetAssociatedObjectIdsAt(i);
                Require(expected.SetEquals(contourIds.Cast<ObjectId>()),
                    "native clone did not translate hatch contour references: " + source.Handle);
            }
            copy.EvaluateHatch(true);
            var original = source.GeometricExtents;
            var actual = copy.GeometricExtents;
            Require(Near(original.MinPoint.TransformBy(transform), actual.MinPoint) &&
                Near(original.MaxPoint.TransformBy(transform), actual.MaxPoint),
                "transformed hatch bounds differ from the expected contour bounds: " + source.Handle);
        }

        private static void VerifyBlock(BlockReference source, BlockReference copy, Transaction sourceTx,
            Transaction targetTx, Dictionary<ObjectId, ObjectId> ids, Matrix3d transform)
        {
            Require(copy.IsDynamicBlock == source.IsDynamicBlock &&
                ids.TryGetValue(source.BlockTableRecord, out var definition) && copy.BlockTableRecord == definition &&
                Near(source.Position.TransformBy(transform), copy.Position) &&
                copy.AttributeCollection.Count == source.AttributeCollection.Count,
                "native clone did not retain the block definition, position or attributes: " + source.Handle);
            if (source.IsDynamicBlock)
                Require(ids.TryGetValue(source.DynamicBlockTableRecord, out var dynamicDefinition) &&
                    copy.DynamicBlockTableRecord == dynamicDefinition,
                    "native clone did not retain the dynamic block definition: " + source.Handle);
            foreach (ObjectId attributeId in source.AttributeCollection)
            {
                var original = (AttributeReference)sourceTx.GetObject(attributeId, OpenMode.ForRead);
                Require(ids.TryGetValue(attributeId, out var newId), "native clone omitted an attribute: " + original.Handle);
                var clone = (AttributeReference)targetTx.GetObject(newId, OpenMode.ForRead);
                Require(clone.OwnerId == copy.ObjectId && clone.Tag == original.Tag &&
                    clone.TextString == original.TextString && clone.IsMTextAttribute == original.IsMTextAttribute &&
                    Near(original.Position.TransformBy(transform), clone.Position),
                    "native clone did not retain an attribute value or position: " + original.Handle);
            }
        }

        private static bool Near(Point3d expected, Point3d actual) =>
            expected.DistanceTo(actual) <= 1e-8 * Math.Max(1, expected.DistanceTo(Point3d.Origin));

        private static string CleanupAfterFailure(Database db, ObjectId owner, IdMapping mapping, bool cloneReturned)
        {
            // Some native clones may outlive managed transaction abort. Erase only ObjectIds
            // allocated to this clone; never erase a reused symbol or a pre-existing entity.
            try
            {
                var remaining = ReadClonedIds(mapping).Values
                    .Where(id => id != owner && id.IsValid && !id.IsErased && !id.IsEffectivelyErased && id.Database == db)
                    .Distinct().ToArray();
                if (remaining.Length > 0)
                {
                    using (var tx = db.TransactionManager.StartTransaction())
                    {
                        foreach (ObjectId id in remaining)
                        {
                            if (id.IsErased || id.IsEffectivelyErased)
                                continue;
                            var obj = tx.GetObject(id, OpenMode.ForRead);
                            if (obj is Entity && obj.OwnerId == owner)
                            {
                                obj.UpgradeOpen();
                                obj.Erase();
                            }
                        }
                        var purgeable = new ObjectIdCollection(remaining
                            .Where(id => !id.IsErased && !id.IsEffectivelyErased).ToArray());
                        // Repeated passes handle ownership/reference order among newly cloned records.
                        while (purgeable.Count > 0)
                        {
                            int previous = purgeable.Count;
                            db.Purge(purgeable);
                            foreach (ObjectId id in purgeable)
                                if (!id.IsErased && !id.IsEffectivelyErased)
                                    tx.GetObject(id, OpenMode.ForWrite).Erase();
                            purgeable = new ObjectIdCollection(remaining
                                .Where(id => !id.IsErased && !id.IsEffectivelyErased).ToArray());
                            if (purgeable.Count >= previous)
                                break;
                        }
                        tx.Commit();
                    }
                }
                bool leftovers = remaining.Any(id => !id.IsErased && !id.IsEffectivelyErased);
                return cloneReturned && !leftovers
                    ? "all mapped destination objects were rolled back"
                    : "destination cleanup could not be verified; inspect the drawing before retrying";
            }
            catch (Exception ex)
            {
                return "destination cleanup failed; inspect the drawing before retrying: " + ErrorSanitizer.Sanitize(ex.Message);
            }
        }

        internal static void Require(bool condition, string message)
        {
            if (!condition)
                throw new ArgumentException(message);
        }
    }
}
