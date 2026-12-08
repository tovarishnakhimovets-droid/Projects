using System;
using System.Collections.Generic;
using Autodesk.AutoCAD.DatabaseServices;
using Bimwright.Dwg.Plugin.Cad;
using static Bimwright.Dwg.Plugin.Documents.CopyBetweenDocumentsService;

namespace Bimwright.Dwg.Plugin.Documents
{
    // WblockCloneObjects with Ignore binds colliding names to the existing records. Accept
    // those bindings only when preflight has checked the actual source dependency.
    internal sealed class CopyDependencyCheck
    {
        private readonly Transaction _source;
        private readonly Transaction _target;
        private readonly LayerTable _layers;
        private readonly LinetypeTable _linetypes;
        private readonly TextStyleTable _textStyles;
        private readonly BlockTable _blocks;
        private readonly bool _colorDependentPlotStyles;
        private readonly HashSet<ObjectId> _checked = new HashSet<ObjectId>();
        private readonly Dictionary<ObjectId, ObjectId> _allowedReuses = new Dictionary<ObjectId, ObjectId>();

        internal CopyDependencyCheck(Database sourceDb, Database targetDb, Transaction source, Transaction target)
        {
            _colorDependentPlotStyles = sourceDb.PlotStyleMode;
            Require(_colorDependentPlotStyles == targetDb.PlotStyleMode,
                "source and target use different plot style modes (CTB / STB)");
            _source = source;
            _target = target;
            _layers = (LayerTable)target.GetObject(targetDb.LayerTableId, OpenMode.ForRead);
            _linetypes = (LinetypeTable)target.GetObject(targetDb.LinetypeTableId, OpenMode.ForRead);
            _textStyles = (TextStyleTable)target.GetObject(targetDb.TextStyleTableId, OpenMode.ForRead);
            _blocks = (BlockTable)target.GetObject(targetDb.BlockTableId, OpenMode.ForRead);
            // AutoCAD can put these built-in records in IdMapping implicitly.
            CheckLinetype(sourceDb.ByBlockLinetype);
            CheckLinetype(sourceDb.ByLayerLinetype);
            CheckLinetype(sourceDb.ContinuousLinetype);
        }

        internal void Inspect(Entity entity, int depth = 0)
        {
            Require(depth <= 32, "nested block depth exceeds 32");
            if (!Visit(entity.ObjectId))
                return;
            Require(entity.Annotative != AnnotativeStates.True && !entity.HasFields,
                "annotative or field-bearing entity requires separate handling: " + entity.Handle);
            Require(StandardMaterial(entity.MaterialId, _source), "custom material on entity " + entity.Handle);
            Require(_colorDependentPlotStyles || StandardPlotStyle(entity.PlotStyleName),
                "custom named plot style on entity " + entity.Handle);
            CheckLayer(entity.LayerId);
            CheckLinetype(entity.LinetypeId);

            if (entity.GetType() == typeof(BlockReference))
            {
                var block = (BlockReference)entity;
                CheckBlock(block.BlockTableRecord, depth + 1);
                if (block.IsDynamicBlock)
                    CheckBlock(block.DynamicBlockTableRecord, depth + 1);
                foreach (ObjectId id in block.AttributeCollection)
                    Inspect((AttributeReference)_source.GetObject(id, OpenMode.ForRead), depth);
            }
            else if (entity is DBText text)
            {
                CheckTextStyle(text.TextStyleId);
            }
            else if (entity is MText mtext)
            {
                CheckTextStyle(mtext.TextStyleId);
            }
            else
            {
                Require(entity is Line || entity is Arc || entity is Circle || entity is Ellipse || entity is Spline ||
                    entity is Polyline || entity is Polyline2d || entity is Polyline3d || entity is Hatch ||
                    entity is Solid || entity is Solid3d || entity is Region || entity is Face || entity is DBPoint,
                    "unsupported native dependency class: " + entity.GetType().Name + " (" + entity.Handle + ")");
            }
        }

        private void CheckBlock(ObjectId id, int depth)
        {
            if (!Visit(id))
                return;
            var block = (BlockTableRecord)_source.GetObject(id, OpenMode.ForRead);
            Require(!block.IsLayout && !block.IsDependent && !block.IsFromExternalReference && !block.IsFromOverlayReference,
                "external block definition is unsupported: " + block.Name);
            Require(block.Annotative != AnnotativeStates.True, "annotative block is unsupported: " + block.Name);
            // AutoCAD assigns destination names to its internal anonymous records.
            if (!block.IsAnonymous)
                Require(!_blocks.Has(block.Name), "block definition name already exists in target: " + block.Name);
            foreach (ObjectId child in block)
                Inspect((Entity)_source.GetObject(child, OpenMode.ForRead), depth);
        }

        private void CheckLayer(ObjectId id)
        {
            if (!Visit(id))
                return;
            var source = (LayerTableRecord)_source.GetObject(id, OpenMode.ForRead);
            Require(!source.IsDependent, "XREF-dependent source layer cannot be imported: " + source.Name);
            Require(StandardMaterial(source.MaterialId, _source), "custom material on source layer " + source.Name);
            Require(_colorDependentPlotStyles || StandardPlotStyle(source.PlotStyleName),
                "custom named plot style on source layer " + source.Name);
            CheckLinetype(source.LinetypeObjectId);
            if (!_layers.Has(source.Name))
            {
                Require(!source.IsLocked, "cannot import a locked layer: " + source.Name);
                return;
            }
            var target = (LayerTableRecord)_target.GetObject(_layers[source.Name], OpenMode.ForRead);
            var sourceColor = source.Color;
            var targetColor = target.Color;
            Require(!target.IsDependent && !target.IsLocked &&
                sourceColor.ColorMethod == targetColor.ColorMethod && sourceColor.ColorValue == targetColor.ColorValue &&
                sourceColor.ColorIndex == targetColor.ColorIndex &&
                source.LineWeight == target.LineWeight && source.Transparency.Equals(target.Transparency) &&
                source.IsPlottable == target.IsPlottable && source.IsFrozen == target.IsFrozen &&
                source.IsOff == target.IsOff && source.IsHidden == target.IsHidden &&
                (_colorDependentPlotStyles || SameName(source.PlotStyleName, target.PlotStyleName)) &&
                SameName(MaterialName(source.MaterialId, _source), MaterialName(target.MaterialId, _target)) &&
                _allowedReuses.TryGetValue(source.LinetypeObjectId, out var linetype) && target.LinetypeObjectId == linetype,
                "layer name conflicts with different settings, or target layer is locked: " + source.Name);
            _allowedReuses.Add(id, target.ObjectId);
        }

        private void CheckLinetype(ObjectId id)
        {
            if (!Visit(id))
                return;
            var source = (LinetypeTableRecord)_source.GetObject(id, OpenMode.ForRead);
            Require(!source.IsDependent, "dependent linetype is unsupported: " + source.Name);
            for (int i = 0; i < source.NumDashes; i++)
                if (!source.ShapeStyleAt(i).IsNull)
                    CheckTextStyle(source.ShapeStyleAt(i));
            if (!_linetypes.Has(source.Name))
                return;
            var target = (LinetypeTableRecord)_target.GetObject(_linetypes[source.Name], OpenMode.ForRead);
            bool same = !target.IsDependent && source.PatternLength == target.PatternLength && source.NumDashes == target.NumDashes;
            // The text/shape placement, offsets and rotations of complex linetypes can
            // differ despite matching dash lengths. Refuse to reuse such named records.
            for (int i = 0; same && i < source.NumDashes; i++)
                same = source.DashLengthAt(i) == target.DashLengthAt(i) &&
                    source.ShapeStyleAt(i).IsNull && target.ShapeStyleAt(i).IsNull;
            Require(same, "linetype name conflicts with an incompatible definition: " + source.Name);
            _allowedReuses.Add(id, target.ObjectId);
        }

        private void CheckTextStyle(ObjectId id)
        {
            if (!Visit(id))
                return;
            var source = (TextStyleTableRecord)_source.GetObject(id, OpenMode.ForRead);
            Require(!source.IsDependent && source.Annotative != AnnotativeStates.True,
                "dependent or annotative text style is unsupported: " + source.Name);
            if (!_textStyles.Has(source.Name))
                return;
            var target = (TextStyleTableRecord)_target.GetObject(_textStyles[source.Name], OpenMode.ForRead);
            var before = CadTextStyleMetadata.Describe(source);
            var after = CadTextStyleMetadata.Describe(target);
            bool same = !target.IsDependent && target.Annotative != AnnotativeStates.True &&
                before["font_metadata_error"] == null && after["font_metadata_error"] == null &&
                source.FlagBits == target.FlagBits;
            foreach (var key in new[] { "font_file", "big_font_file", "typeface" })
                same &= SameName((string)before[key], (string)after[key]);
            foreach (var key in new[] { "text_size", "width_factor", "oblique", "is_vertical", "is_shape_file",
                "bold", "italic", "character_set", "pitch_and_family" })
                same &= Equals(before[key], after[key]);
            Require(same, "text style name conflicts with an incompatible definition: " + source.Name);
            _allowedReuses.Add(id, target.ObjectId);
        }

        internal void VerifyReusedSymbols(IdMapping mapping, Transaction target)
        {
            foreach (IdPair pair in mapping)
            {
                if (pair.IsCloned || pair.Value.IsNull)
                    continue;
                var old = _source.GetObject(pair.Key, OpenMode.ForRead) as SymbolTableRecord;
                if (old == null || old is BlockTableRecord owner && owner.IsLayout)
                    continue;
                if (!_checked.Contains(pair.Key) && !old.IsDependent && IsImplicitSymbol(old))
                {
                    var existing = target.GetObject(pair.Value, OpenMode.ForRead) as SymbolTableRecord;
                    if (existing != null && !existing.IsDependent &&
                        old.GetType() == existing.GetType() && SameName(old.Name, existing.Name))
                        continue;
                }
                Require(_allowedReuses.TryGetValue(pair.Key, out var expected) && expected == pair.Value,
                    "native clone reused an unverified " + old.GetType().Name + ": " + old.Name);
            }
        }

        private static bool IsImplicitSymbol(SymbolTableRecord record)
        {
            // Wblock can include these common drawing records in the mapping even
            // when the selected objects do not use them. Explicit uses follow preflight.
            if (record is LayerTableRecord)
                return SameName(record.Name, "0") || SameName(record.Name, "Defpoints");
            if (record is TextStyleTableRecord || record is DimStyleTableRecord)
                return SameName(record.Name, "Standard");
            return record is RegAppTableRecord || record is ViewportTableRecord ||
                record is ViewTableRecord || record is UcsTableRecord;
        }

        private bool Visit(ObjectId id)
        {
            Require(!id.IsNull && id.IsValid && !id.IsErased && !id.IsEffectivelyErased,
                "a native dependency is missing or erased");
            if (!_checked.Add(id))
                return false;
            Require(_checked.Count <= 8192, "copy dependency graph exceeds 8192 objects");
            return true;
        }

        private static string MaterialName(ObjectId id, Transaction tx) =>
            id.IsNull ? null : ((Material)tx.GetObject(id, OpenMode.ForRead)).Name;

        private static bool StandardMaterial(ObjectId id, Transaction tx)
        {
            string name = MaterialName(id, tx);
            return name == null || SameName(name, "ByLayer") || SameName(name, "ByBlock") || SameName(name, "Global");
        }

        private static bool StandardPlotStyle(string name) =>
            string.IsNullOrEmpty(name) || SameName(name, "ByLayer") || SameName(name, "ByBlock") ||
            SameName(name, "ByColor") || SameName(name, "Normal");

        private static bool SameName(string left, string right) =>
            string.Equals(left, right, StringComparison.OrdinalIgnoreCase);
    }
}
