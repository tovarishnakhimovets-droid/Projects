using System;
using System.Collections.Generic;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;
using Bimwright.Dwg.Plugin.Drawing;
using Bimwright.Dwg.Plugin.Layers;
using Newtonsoft.Json.Linq;

namespace Bimwright.Dwg.Plugin.Handlers
{
    public sealed class SetLayerFrozenHandler : IAcadCommand
    {
        public string Name => "set_layer_frozen";
        public string Description => "Globally freeze or thaw layers in the active DWG, including XREF-dependent layers.";
        public CommandSchema Schema => CommandSchemas.SetLayerFrozen;

        public CommandResult Execute(Document doc, JToken parameters)
        {
            if (!LayerFrozenInput.TryParse(parameters, out var input, out var error))
                return CommandResult.Fail(error);

            try
            {
                return SetFrozen(doc, input);
            }
            catch (Exception ex)
            {
                return CommandResult.Fail("failed to set layer frozen state: " + ErrorSanitizer.Sanitize(ex.Message));
            }
        }

        // DocumentInvoker holds the document lock on AutoCAD's main thread.
        private static CommandResult SetFrozen(Document doc, LayerFrozenInput input)
        {
            if (doc == null) return CommandResult.Fail("an active document is required");
            var error = DocumentGuard.Validate(doc, input.ExpectedDocument, input.ExpectedFingerprint);
            if (error != null) return CommandResult.Fail(error);
            if (doc.IsReadOnly) return CommandResult.Fail("drawing is read-only");
            if (!doc.Editor.IsQuiescent)
                return CommandResult.Fail("finish the active AutoCAD command before changing layer visibility");

            var db = doc.Database;
            bool apply = !input.DryRun && input.WouldChangeCount > 0;
            using (var tx = apply
                ? db.TransactionManager.StartTransaction()
                : (Transaction)db.TransactionManager.StartOpenCloseTransaction())
            {
                var table = (LayerTable)tx.GetObject(db.LayerTableId, OpenMode.ForRead);
                var targets = new List<(LayerFrozenChange Change, LayerTableRecord Layer)>(input.Changes.Count);
                foreach (var change in input.Changes)
                {
                    if (!table.Has(change.Layer)) return CommandResult.Fail($"layer not found: {change.Layer}");
                    var id = table[change.Layer];
                    if (id.IsErased) return CommandResult.Fail($"layer is erased: {change.Layer}");
                    var layer = (LayerTableRecord)tx.GetObject(id, OpenMode.ForRead);
                    if (!string.Equals(layer.Name, change.Layer, StringComparison.Ordinal))
                        return CommandResult.Fail($"use the exact layer name from dwg_list_layers: {layer.Name}");
                    error = CheckState(db, change, layer);
                    if (error != null) return CommandResult.Fail(error);
                    targets.Add((change, layer));
                }

                if (apply)
                {
                    // Resolve all write-open failures before any setter. These layer
                    // records belong to the host drawing, including XREF-dependent names.
                    for (int i = 0; i < targets.Count; i++)
                    {
                        var (change, layer) = targets[i];
                        if (change.ExpectedFrozen == change.NewFrozen) continue;
                        var writable = (LayerTableRecord)tx.GetObject(layer.ObjectId, OpenMode.ForWrite);
                        if (!writable.IsWriteEnabled)
                            return CommandResult.Fail($"layer is read-only: {change.Layer}");
                        targets[i] = (change, writable);
                    }

                    foreach (var (change, layer) in targets)
                    {
                        error = CheckState(db, change, layer);
                        if (error != null) return CommandResult.Fail(error);
                    }
                    error = DocumentGuard.Validate(doc, input.ExpectedDocument, input.ExpectedFingerprint);
                    if (error != null) return CommandResult.Fail(error);

                    foreach (var (change, layer) in targets)
                        if (change.ExpectedFrozen != change.NewFrozen)
                            layer.IsFrozen = change.NewFrozen;
                }

                var results = new List<object>(targets.Count);
                foreach (var (change, layer) in targets)
                {
                    bool actual = layer.IsFrozen;
                    if (actual != (apply ? change.NewFrozen : change.ExpectedFrozen))
                        return CommandResult.Fail($"layer frozen state failed readback: {change.Layer}");
                    results.Add(new
                    {
                        name = change.Layer,
                        is_xref_dependent = layer.IsDependent,
                        before_frozen = change.ExpectedFrozen,
                        after_frozen = actual,
                        requested_frozen = change.NewFrozen
                    });
                }
                error = DocumentGuard.Validate(doc, input.ExpectedDocument, input.ExpectedFingerprint);
                if (error != null) return CommandResult.Fail(error);

                var response = CommandResult.Success(new
                {
                    document_path = input.ExpectedDocument,
                    fingerprint = input.ExpectedFingerprint,
                    dry_run = input.DryRun,
                    committed = apply,
                    atomic = true,
                    saved = false,
                    checked_count = targets.Count,
                    changed_count = apply ? input.WouldChangeCount : 0,
                    would_change_count = input.WouldChangeCount,
                    readback_verified = apply,
                    layers = results
                });
                if (apply) tx.Commit();
                return response;
            }
        }

        private static string CheckState(Database db, LayerFrozenChange change, LayerTableRecord layer)
        {
            bool actual = layer.IsFrozen;
            if (actual != change.ExpectedFrozen)
                return $"layer {change.Layer}: expected_frozen conflict (actual: {(actual ? "true" : "false")})";
            if (change.NewFrozen && layer.ObjectId == db.Clayer)
                return $"layer {change.Layer}: the current layer cannot be frozen";
            return null;
        }
    }
}
