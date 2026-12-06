using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.Colors;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;
using Bimwright.Dwg.Plugin.Drawing;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Bimwright.Dwg.Plugin.Tables
{
    // Native calls run only under DocumentInvoker's main-thread document lock.
    internal static class TableService
    {
        private const int BudgetMilliseconds = 15000;
        private const int MaximumResponseBytes = 4 * 1024 * 1024;

        internal static JObject Read(Document doc, TableReadInput input)
        {
            ValidateDocument(doc, input.ExpectedDocument, input.ExpectedFingerprint);
            var watch = Stopwatch.StartNew();
            using (var tx = doc.Database.TransactionManager.StartOpenCloseTransaction())
            {
                var table = OpenTable(doc.Database, tx, input.HandleValue);
                var result = Describe(table, tx, input.Range, watch);
                ValidateDocument(doc, input.ExpectedDocument, input.ExpectedFingerprint);
                result["read_only"] = true;
                result["document_path"] = input.ExpectedDocument;
                result["fingerprint"] = input.ExpectedFingerprint;
                result["text_fit_verified"] = false;
                CheckResponse(result);
                return result;
            }
        }

        internal static JObject Write(Document doc, TableWriteInput input)
        {
            ValidateDocument(doc, input.ExpectedDocument, input.ExpectedFingerprint);
            Require(!doc.IsReadOnly, "drawing is read-only");
            Require(doc.Editor.IsQuiescent, "finish the active AutoCAD command before editing table cells");
            var watch = Stopwatch.StartNew();
            var db = doc.Database;
            using (var tx = input.DryRun
                ? (Transaction)db.TransactionManager.StartOpenCloseTransaction()
                : db.TransactionManager.StartTransaction())
            {
                var table = OpenTable(db, tx, input.HandleValue);
                var layer = tx.GetObject(table.LayerId, OpenMode.ForRead) as LayerTableRecord;
                Require(layer != null && !layer.IsLocked && !layer.IsDependent, "table layer must be local and unlocked");
                var changes = input.Changes.ToDictionary(change => (change.Row, change.Column));
                var styleNames = new Dictionary<ObjectId, string>();
                int rows = table.Rows.Count, columns = table.Columns.Count;
                Require(rows > 0 && columns > 0 && (long)rows * columns <= TableReadInput.MaxCells,
                    "table writes require a table containing 1-10000 cells for preservation checks");
                int changedCount = 0;
                foreach (var change in input.Changes)
                {
                    Time(watch);
                    Require(change.Row < rows && change.Column < columns, CellError(change.Row, change.Column, "cell is outside the table"));
                    var target = ReadCell(table, tx, change.Row, change.Column, styleNames);
                    RequireWritableCell(target, change);
                    Require(string.Equals((string)target["displayed_text"], change.ExpectedText, StringComparison.Ordinal),
                        CellError(change.Row, change.Column, "expected_text conflict"));
                    if (!string.Equals(change.ExpectedText, change.NewText, StringComparison.Ordinal)) changedCount++;
                }

                var response = new JObject
                {
                    ["document_path"] = input.ExpectedDocument, ["fingerprint"] = input.ExpectedFingerprint,
                    ["handle"] = table.Handle.ToString(), ["rows"] = rows, ["columns"] = columns,
                    ["dry_run"] = input.DryRun, ["committed"] = false, ["atomic"] = true, ["saved"] = false,
                    ["checked_count"] = input.Changes.Count, ["changed_count"] = 0,
                    ["would_change_count"] = changedCount, ["readback_verified"] = false
                };
                if (input.DryRun || changedCount == 0) return response;

                // Snapshot the table before the first setter, including unrelated
                // cells and all row/column sizes. A mismatch aborts the transaction.
                var geometry = CaptureGeometry(table, 0, 0, rows - 1, columns - 1);
                var original = new JObject[rows, columns];
                for (int row = 0; row < rows; row++)
                {
                    Time(watch);
                    for (int column = 0; column < columns; column++)
                    {
                        var cell = ReadCell(table, tx, row, column, styleNames);
                        original[row, column] = PreservationState(cell, changes.ContainsKey((row, column)));
                    }
                }

                ValidateDocument(doc, input.ExpectedDocument, input.ExpectedFingerprint);
                table = (Table)tx.GetObject(table.ObjectId, OpenMode.ForWrite);
                foreach (var change in input.Changes)
                {
                    Time(watch);
                    if (string.Equals(change.ExpectedText, change.NewText, StringComparison.Ordinal)) continue;
                    var cell = table.Cells[change.Row, change.Column];
                    // Set only the first value, keeping the native cell properties
                    // and content style. Empty input clears text without deleting
                    // the content object and its formatting.
                    if (cell.Contents.Count == 0) cell.Contents.Add();
                    cell.Contents[0].SetValue(change.NewText.Replace("\n", "\\P"), ParseOption.PreserveMtextFormat);
                }
                RestoreDimensions(table, geometry);
                table.RecomputeTableBlock(true);
                Require(rows == table.Rows.Count && columns == table.Columns.Count, "native TABLE shape changed during text update");
                VerifyGeometry(geometry, CaptureGeometry(table, 0, 0, rows - 1, columns - 1));
                var verified = new JArray();
                for (int row = 0; row < rows; row++)
                {
                    Time(watch);
                    for (int column = 0; column < columns; column++)
                    {
                        var cell = ReadCell(table, tx, row, column, styleNames);
                        bool requested = changes.TryGetValue((row, column), out var change);
                        if (requested)
                        {
                            RequireWritableCell(cell, change);
                            Require(string.Equals((string)cell["displayed_text"], change.NewText, StringComparison.Ordinal),
                                CellError(row, column, "native text readback does not match new_text"));
                            verified.Add(new JObject
                            {
                                ["row"] = row, ["column"] = column,
                                ["displayed_text"] = cell["displayed_text"], ["raw_text"] = cell["raw_text"]
                            });
                        }
                        Require(JToken.DeepEquals(original[row, column], PreservationState(cell, requested)),
                            CellError(row, column, "native cell content or appearance changed outside the requested text"));
                    }
                }
                ValidateDocument(doc, input.ExpectedDocument, input.ExpectedFingerprint);
                response["committed"] = true;
                response["changed_count"] = changedCount;
                response["readback_verified"] = true;
                response["cells"] = verified;
                CheckResponse(response);
                Time(watch);
                tx.Commit();
                return response;
            }
        }

        private static Table OpenTable(Database db, Transaction tx, long handle)
        {
            Require(db.TryGetObjectId(new Handle(handle), out var id) && !id.IsNull &&
                !id.IsErased && !id.IsEffectivelyErased, "table handle was not found");
            var table = tx.GetObject(id, OpenMode.ForRead) as Table;
            Require(table != null, "handle does not identify a native Table");
            var owner = tx.GetObject(table.OwnerId, OpenMode.ForRead) as BlockTableRecord;
            Require(owner != null && owner.IsLayout && !owner.IsDependent &&
                !owner.IsFromExternalReference && !owner.IsFromOverlayReference,
                "table must belong directly to a local drawing layout");
            return table;
        }

        private static void ValidateDocument(Document doc, string path, string fingerprint)
        {
            Require(doc != null, "an active document is required");
            Require(DocumentGuard.Validate(doc, path, fingerprint));
        }

        private static JObject Describe(Table table, Transaction tx, TableReadRange range, Stopwatch watch)
        {
            int rows = table.Rows.Count, columns = table.Columns.Count;
            int startRow = range?.StartRow ?? 0, startColumn = range?.StartColumn ?? 0;
            int endRow = range?.EndRow ?? rows - 1, endColumn = range?.EndColumn ?? columns - 1;
            Require(endRow < rows && endColumn < columns, "range extends outside the table");
            Require(endRow >= startRow && endColumn >= startColumn &&
                ((long)endRow - startRow + 1) * ((long)endColumn - startColumn + 1) <= TableReadInput.MaxCells,
                "range must contain 1-10000 cells; pass a smaller range");

            var cells = new JArray();
            var details = new JArray();
            var formats = new JArray();
            var merges = new JArray();
            var seenMerges = new HashSet<(int, int, int, int)>();
            var styleNames = new Dictionary<ObjectId, string>();
            int textCount = 0;
            for (int row = startRow; row <= endRow; row++)
            {
                Time(watch);
                var cellRow = new JArray();
                for (int column = startColumn; column <= endColumn; column++)
                {
                    var cell = ReadCell(table, tx, row, column, styleNames);
                    textCount += CountText(cell);
                    Require(textCount <= TableReadInput.MaxTextLength, "table range text exceeds 200000 characters");
                    if (cell["merge_range"] is JObject merge && seenMerges.Add(
                        ((int)merge["top"], (int)merge["left"], (int)merge["bottom"], (int)merge["right"])))
                        merges.Add(merge);
                    var format = (JObject)cell["format"].DeepClone();
                    format["row"] = row;
                    format["column"] = column;
                    format["is_merged_non_anchor"] = cell["is_merged_non_anchor"];
                    if ((bool)cell["is_merged_non_anchor"]) format["merge_anchor"] = cell["merge_anchor"];
                    formats.Add(format);
                    cellRow.Add(cell["displayed_text"]);
                    details.Add(cell);
                }
                cells.Add(cellRow);
            }

            var result = CaptureGeometry(table, startRow, startColumn, endRow, endColumn);
            var bounds = table.GeometricExtents;
            result["handle"] = table.Handle.ToString();
            result["type"] = "Table";
            result["layer"] = table.Layer;
            result["rows"] = rows;
            result["columns"] = columns;
            result["range"] = new JObject
            {
                ["start_row"] = startRow, ["start_column"] = startColumn,
                ["end_row"] = endRow, ["end_column"] = endColumn
            };
            result["cells"] = cells;
            result["cell_details"] = details;
            result["cell_formats"] = formats;
            result["merges"] = merges;
            result["bounds"] = new JObject { ["min"] = Point(bounds.MinPoint), ["max"] = Point(bounds.MaxPoint) };
            result["complete"] = true;
            result["text_characters"] = textCount;
            return result;
        }

        private static JObject CaptureGeometry(Table table, int startRow, int startColumn, int endRow, int endColumn)
        {
            var rowHeights = new JArray();
            var columnWidths = new JArray();
            for (int row = startRow; row <= endRow; row++) rowHeights.Add(Finite(table.Rows[row].Height));
            for (int column = startColumn; column <= endColumn; column++) columnWidths.Add(Finite(table.Columns[column].Width));
            return new JObject
            {
                ["insertion_point"] = Point(table.Position), ["direction"] = Vector(table.Direction),
                ["normal"] = Vector(table.Normal), ["flow_direction"] = TableFlowDirectionValue.Name((int)table.FlowDirection),
                ["width"] = Finite(table.Width), ["height"] = Finite(table.Height),
                ["column_widths"] = columnWidths, ["row_heights"] = rowHeights,
                ["table_style_handle"] = HandleOf(table.TableStyle)
            };
        }

        private static void RestoreDimensions(Table table, JObject expected)
        {
            // Text growth can make AutoCAD increase a row or column on the
            // setter. Reapply the original dimensions inside the transaction
            // before rebuilding the display block. If AutoCAD enforces a
            // different minimum, the final check aborts the whole write.
            var widths = (JArray)expected["column_widths"];
            for (int column = 0; column < widths.Count; column++)
                if (table.Columns[column].Width != (double)widths[column])
                    table.Columns[column].Width = (double)widths[column];
            var heights = (JArray)expected["row_heights"];
            for (int row = 0; row < heights.Count; row++)
                if (table.Rows[row].Height != (double)heights[row])
                    table.Rows[row].Height = (double)heights[row];
        }

        private static void VerifyGeometry(JObject expected, JObject actual)
        {
            foreach (var member in expected.Properties())
            {
                var readback = actual[member.Name];
                if (JToken.DeepEquals(member.Value, readback)) continue;
                if (member.Value is JArray before && readback is JArray after && before.Count == after.Count)
                    for (int index = 0; index < before.Count; index++)
                        if (!JToken.DeepEquals(before[index], after[index]))
                            throw new InvalidOperationException("native TABLE " + member.Name + "[" + index + "] changed: " +
                                before[index].ToString(Formatting.None) + " -> " + after[index].ToString(Formatting.None));
                throw new InvalidOperationException("native TABLE " + member.Name + " changed: " +
                    member.Value.ToString(Formatting.None) + " -> " + readback?.ToString(Formatting.None));
            }
        }

        private static JObject ReadCell(Table table, Transaction tx, int row, int column,
            Dictionary<ObjectId, string> styleNames)
        {
            try
            {
                var cell = table.Cells[row, column];
                var merge = MergeBounds(cell, table.Rows.Count, table.Columns.Count);
                bool nonAnchor = merge != null && (merge.Top != row || merge.Left != column);
                var state = cell.State;
                var dataLink = cell.DataLink;
                var contents = new JArray();
                for (int index = 0; index < cell.Contents.Count; index++)
                    contents.Add(ReadContent(cell.Contents[index], tx, styleNames));
                bool hasField = contents.Any(content => (bool)content["has_field"]);
                bool hasFormula = contents.Any(content => (bool)content["has_formula"]);
                var format = nonAnchor ? new JObject() : CellAppearance(cell, tx, styleNames);
                // A covered cell has no displayed text of its own. Its raw
                // per-content entries still describe any data AutoCAD retained.
                string displayed = nonAnchor ? string.Empty : string.Join("\n", contents.Select(content => (string)content["displayed_text"]));
                return new JObject
                {
                    ["row"] = row, ["column"] = column,
                    ["displayed_text"] = displayed,
                    ["raw_text"] = string.Join("\n", contents.Select(content => (string)content["raw_text"])),
                    ["has_inline_format"] = contents.Any(content => (bool)content["has_inline_format"]),
                    ["has_data_format"] = contents.Any(content => !string.IsNullOrEmpty((string)content["data_format"])),
                    ["is_merged"] = merge != null, ["is_merged_non_anchor"] = nonAnchor,
                    ["merge_range"] = merge == null ? null : new JObject
                    {
                        ["top"] = merge.Top, ["left"] = merge.Left, ["bottom"] = merge.Bottom, ["right"] = merge.Right
                    },
                    ["merge_anchor"] = merge == null ? null : new JObject { ["row"] = merge.Top, ["column"] = merge.Left },
                    ["has_field"] = hasField, ["has_formula"] = hasFormula,
                    ["is_linked"] = cell.IsLinked == true || !dataLink.IsNull || HasFlag(state, CellStates.Linked) == true,
                    ["data_link_handle"] = HandleOf(dataLink),
                    ["cell_state"] = state.HasValue ? new JValue((int)state.Value) : JValue.CreateNull(),
                    ["content_locked"] = HasFlag(state, CellStates.ContentLocked),
                    ["content_read_only"] = HasFlag(state, CellStates.ContentReadOnly),
                    ["format_locked"] = HasFlag(state, CellStates.FormatLocked),
                    ["format_read_only"] = HasFlag(state, CellStates.FormatReadOnly),
                    ["is_content_editable"] = cell.IsContentEditable,
                    ["is_format_editable"] = cell.IsFormatEditable,
                    ["format"] = format, ["contents"] = contents
                };
            }
            catch (Exception ex)
            {
                throw new InvalidOperationException(CellError(row, column, ex.Message), ex);
            }
        }

        private static TableMerge MergeBounds(Cell cell, int rows, int columns)
        {
            // GetMergeRange works for any member, including when the anchor is
            // outside the requested rectangle.
            var merge = cell.GetMergeRange();
            if (merge == null || merge.IsNull) return null;
            Require(merge.TopRow >= 0 && merge.LeftColumn >= 0 && merge.BottomRow < rows && merge.RightColumn < columns &&
                merge.TopRow <= cell.Row && cell.Row <= merge.BottomRow &&
                merge.LeftColumn <= cell.Column && cell.Column <= merge.RightColumn,
                "native merge does not contain its reporting cell");
            return merge.IsSingleCell ? null : new TableMerge(merge.TopRow, merge.LeftColumn, merge.BottomRow, merge.RightColumn);
        }

        private static JObject ReadContent(CellContent content, Transaction tx, Dictionary<ObjectId, string> styleNames)
        {
            var kind = content.ContentTypes;
            var field = content.FieldId;
            bool formula = content.HasFormula;
            var dataType = content.DataType;
            var dataFormat = content.DataFormat;
            string fieldCode = field.IsNull ? null : (tx.GetObject(field, OpenMode.ForRead) as Field)?.GetFieldCode();
            string formulaText = formula ? content.Formula : null;
            string raw = string.Empty, displayed = string.Empty;
            if (kind != CellContentTypes.Block && kind != CellContentTypes.Unknown)
            {
                raw = formulaText ?? fieldCode ?? (dataType.DataType == DataType.String
                    ? content.GetValue(FormatOption.FormatOptionNone) as string ?? content.TextString
                    : content.GetTextString(FormatOption.ForEditing)) ?? string.Empty;
                // Keep paragraph boundaries for editable plain text. Rich and
                // typed values use the native display formatter with MText codes removed.
                displayed = dataType.DataType == DataType.String && !formula && field.IsNull && string.IsNullOrEmpty(dataFormat) &&
                    !HasInlineFormat(raw) ? NormalizePlain(raw) : NormalizePlain(content.GetTextString(FormatOption.IgnoreMtextFormat) ?? string.Empty);
            }
            bool hasField = kind == CellContentTypes.Field || !field.IsNull || raw.Contains("%<");
            return new JObject
            {
                ["kind"] = kind.ToString(), ["data_type"] = dataType.DataType.ToString(), ["unit_type"] = dataType.UnitType.ToString(),
                ["data_format"] = dataFormat, ["raw_text"] = raw, ["displayed_text"] = displayed,
                ["has_inline_format"] = HasInlineFormat(raw) || HasInlineFormat(content.TextString ?? string.Empty),
                ["has_field"] = hasField, ["field_handle"] = HandleOf(field), ["field_code"] = fieldCode,
                ["has_formula"] = formula, ["formula"] = formulaText,
                ["block_handle"] = kind == CellContentTypes.Block ? HandleOf(content.BlockTableRecordId) : null,
                ["text_height"] = Finite(content.TextHeight), ["rotation"] = Finite(content.Rotation * 180 / Math.PI),
                ["text_style"] = StyleName(content.TextStyleId, tx, styleNames),
                ["text_style_handle"] = HandleOf(content.TextStyleId), ["overrides"] = (long)content.Overrides,
                ["color"] = ColorValue(content.ContentColor)
            };
        }

        private static JObject CellAppearance(Cell cell, Transaction tx, Dictionary<ObjectId, string> styleNames)
        {
            var style = cell.TextStyleId;
            return new JObject
            {
                ["text_height"] = NullableNumber(cell.TextHeight),
                ["rotation"] = cell.Contents.Count == 0 ? 0 : Finite(cell.Contents[0].Rotation * 180 / Math.PI),
                ["alignment"] = cell.Alignment.HasValue ? AlignmentName(cell.Alignment.Value) : null,
                ["text_style"] = style.HasValue ? StyleName(style.Value, tx, styleNames) : null,
                ["text_style_handle"] = style.HasValue ? HandleOf(style.Value) : null,
                ["cell_style"] = cell.Style, ["content_layout"] = cell.ContentLayout?.ToString(),
                ["data_format"] = cell.DataFormat, ["content_color"] = ColorValue(cell.ContentColor),
                ["background_color"] = cell.IsBackgroundColorNone == true ? null : ColorValue(cell.BackgroundColor),
                ["horizontal_margin_left"] = NullableNumber(cell.Borders.Left.Margin),
                ["horizontal_margin_right"] = NullableNumber(cell.Borders.Right.Margin),
                ["vertical_margin_top"] = NullableNumber(cell.Borders.Top.Margin),
                ["vertical_margin_bottom"] = NullableNumber(cell.Borders.Bottom.Margin)
            };
        }

        private static string StyleName(ObjectId id, Transaction tx, Dictionary<ObjectId, string> names)
        {
            if (!names.TryGetValue(id, out var name))
            {
                name = id.IsNull ? null : (tx.GetObject(id, OpenMode.ForRead) as TextStyleTableRecord)?.Name;
                names.Add(id, name);
            }
            return name;
        }

        private static string ColorValue(Color color)
        {
            if (color == null) return null;
            using (color) return color.ColorMethod + ":" + color.ColorValue;
        }

        private static void RequireWritableCell(JObject cell, TableCellChange change)
        {
            string prefix = CellError(change.Row, change.Column, "");
            Require(!(bool)cell["is_merged_non_anchor"], prefix + "merged covered cell cannot be written; use its anchor");
            Require((bool?)cell["is_content_editable"] == true &&
                (bool?)cell["content_locked"] == false && (bool?)cell["content_read_only"] == false,
                prefix + "cell content is locked, read-only or unavailable");
            Require(!(bool)cell["is_linked"] && !(bool)cell["has_field"] && !(bool)cell["has_formula"],
                prefix + "data links, fields and formulas cannot be replaced as plain text");
            Require(!(bool)cell["has_inline_format"] && !(bool)cell["has_data_format"],
                prefix + "cell carries inline or value formatting");
            var contents = (JArray)cell["contents"];
            Require(contents.Count <= 1, prefix + "multiple-content cells cannot be replaced as plain text");
            if (contents.Count == 0) return;
            var content = contents[0];
            bool plainString = (string)content["kind"] == nameof(CellContentTypes.Value) &&
                (string)content["data_type"] == nameof(DataType.String) && (string)content["unit_type"] == nameof(UnitType.Unitless);
            bool empty = (string)content["kind"] == nameof(CellContentTypes.Unknown) &&
                string.IsNullOrEmpty((string)content["raw_text"]);
            Require(plainString || empty, prefix + "cell content is not plain text");
        }

        private static JObject PreservationState(JObject cell, bool requested)
        {
            var state = (JObject)cell.DeepClone();
            if (requested)
            {
                state.Remove("raw_text");
                state.Remove("displayed_text");
                // Compare native content appearance separately from whether the
                // first value was previously absent in an empty cell.
                var contents = (JArray)state["contents"];
                var content = contents.Count == 0 ? null : (JObject)contents[0];
                var appearance = (JObject)state["format"];
                var appearanceOverrides = content == null ? CellProperties.Invalid :
                    (CellProperties)(long)content["overrides"] & ~(CellProperties.DataType | CellProperties.DataFormat);
                state["contents"] = new JObject
                {
                    ["text_height"] = content?["text_height"] ?? appearance["text_height"],
                    ["rotation"] = content?["rotation"] ?? appearance["rotation"],
                    ["text_style_handle"] = content?["text_style_handle"] ?? appearance["text_style_handle"],
                    ["overrides"] = (long)appearanceOverrides,
                    ["color"] = content?["color"] ?? appearance["content_color"]
                };
            }
            else if ((bool)state["has_field"] || (bool)state["has_formula"])
            {
                // Preserve actual field/formula source, not a cached display
                // result which may be recalculated from changed cells.
                state.Remove("displayed_text");
                foreach (JObject content in (JArray)state["contents"]) content.Remove("displayed_text");
            }
            return state;
        }

        private static int CountText(JObject cell)
        {
            int count = 0;
            foreach (var content in (JArray)cell["contents"])
                count += ((string)content["raw_text"]).Length + ((string)content["displayed_text"]).Length;
            return count;
        }

        private static bool? HasFlag(CellStates? state, CellStates flag) =>
            state.HasValue ? (bool?)((state.Value & flag) != 0) : null;
        private static string HandleOf(ObjectId id) => id.IsNull ? null : id.Handle.ToString();
        private static string CellError(int row, int column, string error) => "TABLE cell " + row + "," + column + ": " + error;
        private static string NormalizePlain(string value) => value.Replace("\\P", "\n").Replace("\r\n", "\n").Replace("\r", "\n");
        private static bool HasInlineFormat(string value)
        {
            string normalized = NormalizePlain(value);
            return normalized.IndexOfAny(new[] { '\\', '{', '}' }) >= 0 || normalized.Contains("%%");
        }
        private static string AlignmentName(CellAlignment value)
        {
            if (value == CellAlignment.MiddleLeft) return "middle_left";
            if (value == CellAlignment.MiddleRight) return "middle_right";
            if (value == CellAlignment.MiddleCenter) return "middle_center";
            return value.ToString();
        }
        private static double Finite(double value) { Require(!double.IsNaN(value) && !double.IsInfinity(value), "native table contains a non-finite number"); return value; }
        private static JToken NullableNumber(double? value) => value.HasValue ? new JValue(Finite(value.Value)) : JValue.CreateNull();
        private static JObject Point(Point3d value) => new JObject { ["x"] = Finite(value.X), ["y"] = Finite(value.Y), ["z"] = Finite(value.Z) };
        private static JObject Vector(Vector3d value) => new JObject { ["x"] = Finite(value.X), ["y"] = Finite(value.Y), ["z"] = Finite(value.Z) };
        private static void CheckResponse(JObject value) => Require(Encoding.UTF8.GetByteCount(value.ToString(Formatting.None)) <= MaximumResponseBytes, "table readback exceeds 4 MiB UTF-8");
        private static void Time(Stopwatch watch) => Require(watch.ElapsedMilliseconds < BudgetMilliseconds, "15-second cooperative table budget exceeded");
        private static void Require(bool condition, string error) { if (!condition) throw new ArgumentException(error); }
        private static void Require(string error) { if (error != null) throw new ArgumentException(error); }
    }
}
