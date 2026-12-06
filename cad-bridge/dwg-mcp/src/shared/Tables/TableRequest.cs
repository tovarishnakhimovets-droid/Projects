using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Bimwright.Dwg.Plugin.Cad;
using Bimwright.Dwg.Plugin.Drawing;
using Newtonsoft.Json.Linq;

namespace Bimwright.Dwg.Plugin.Tables
{
    public sealed class TableReadRange
    {
        internal TableReadRange(int startRow, int startColumn, int endRow, int endColumn)
        {
            StartRow = startRow;
            StartColumn = startColumn;
            EndRow = endRow;
            EndColumn = endColumn;
        }

        public int StartRow { get; }
        public int StartColumn { get; }
        public int EndRow { get; }
        public int EndColumn { get; }
    }

    public sealed class TableCellChange
    {
        internal TableCellChange(int row, int column, string expectedText, string newText)
        {
            Row = row;
            Column = column;
            ExpectedText = expectedText;
            NewText = newText;
        }

        public int Row { get; }
        public int Column { get; }
        public string ExpectedText { get; }
        public string NewText { get; }
    }

    // Both the stdio server and the in-process handler validate the same wire contract.
    public abstract class TableRequest
    {
        private protected TableRequest(JObject request)
        {
            ExpectedDocument = ReadString(request, "expected_document");
            if (ExpectedDocument.Length > 32768 || DrawingIdentityPolicy.NormalizeDwgPath(ExpectedDocument) == null)
                throw new ArgumentException("expected_document must be a fully qualified DWG path");
            ExpectedFingerprint = ReadString(request, "expected_fingerprint");
            if (!Guid.TryParse(ExpectedFingerprint, out var guid) || guid == Guid.Empty)
                throw new ArgumentException("expected_fingerprint must be a nonempty drawing GUID");
            Handle = ReadString(request, "handle");
            if (Handle.Length > 16)
                throw new ArgumentException("handle must contain at most 16 hexadecimal characters");
            if (!CadWire.TryParseHandleValue(Handle, out var handleValue, out var handleError) || handleValue <= 0)
                throw new ArgumentException(handleError ?? "handle must be a positive hexadecimal identifier");
            HandleValue = handleValue;
        }

        public string ExpectedDocument { get; }
        public string ExpectedFingerprint { get; }
        public string Handle { get; }
        public long HandleValue { get; }

        private protected static JObject ReadObject(JToken token, string name, params string[] fields)
        {
            var value = token as JObject ?? throw new ArgumentException(name + " must be an object");
            foreach (var property in value.Properties())
                if (!fields.Contains(property.Name))
                    throw new ArgumentException(name + " contains an unknown field: " + property.Name);
            return value;
        }

        private protected static int ReadIndex(JObject request, string field)
        {
            var token = request[field];
            if (token?.Type != JTokenType.Integer ||
                !int.TryParse(token.ToString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var index) || index < 0)
                throw new ArgumentException(field + " must be a nonnegative integer");
            return index;
        }

        private protected static string ReadString(JObject request, string field)
        {
            if (request[field]?.Type != JTokenType.String)
                throw new ArgumentException(field + " must be a string");
            return request[field].Value<string>();
        }
    }

    public sealed class TableReadInput : TableRequest
    {
        public const int MaxCells = 10000;
        public const int MaxTextLength = 200000;

        private TableReadInput(JObject request) : base(request)
        {
            var token = request["range"];
            if (token == null || token.Type == JTokenType.Null) return;
            var range = ReadObject(token, "range", "start_row", "start_column", "end_row", "end_column");
            int startRow = ReadIndex(range, "start_row");
            int startColumn = ReadIndex(range, "start_column");
            int endRow = ReadIndex(range, "end_row");
            int endColumn = ReadIndex(range, "end_column");
            if (endRow < startRow || endColumn < startColumn)
                throw new ArgumentException("range end indices must be at or after start indices");
            if (((long)endRow - startRow + 1) * ((long)endColumn - startColumn + 1) > MaxCells)
                throw new ArgumentException("range contains more than " + MaxCells + " cells");
            Range = new TableReadRange(startRow, startColumn, endRow, endColumn);
        }

        public TableReadRange Range { get; }

        public static bool TryParse(JToken token, out TableReadInput input, out string error)
        {
            input = null;
            error = null;
            try
            {
                input = new TableReadInput(ReadObject(token, "params", "expected_document", "expected_fingerprint", "handle", "range"));
                return true;
            }
            catch (ArgumentException ex)
            {
                error = ex.Message;
                return false;
            }
        }
    }

    public sealed class TableWriteInput : TableRequest
    {
        public const int MaxChanges = 1000;
        public const int MaxTextLength = 200000;
        public const int MaxCellTextLength = 20000;

        private TableWriteInput(JObject request) : base(request)
        {
            var dryRun = request["dry_run"];
            if (dryRun != null && dryRun.Type != JTokenType.Boolean)
                throw new ArgumentException("dry_run must be a boolean");
            DryRun = dryRun == null || dryRun.Value<bool>();

            var changes = request["changes"] as JArray;
            if (changes == null || changes.Count == 0 || changes.Count > MaxChanges)
                throw new ArgumentException("changes must contain 1-" + MaxChanges + " entries");

            var result = new List<TableCellChange>(changes.Count);
            var positions = new HashSet<(int Row, int Column)>();
            int textLength = 0;
            foreach (var token in changes)
            {
                var change = ReadObject(token, "change", "row", "column", "expected_text", "new_text");
                int row = ReadIndex(change, "row");
                int column = ReadIndex(change, "column");
                if (!positions.Add((row, column)))
                    throw new ArgumentException("duplicate change for cell " + row + "," + column);

                string expectedText = ReadString(change, "expected_text");
                string newText = ReadString(change, "new_text");
                if (expectedText.Length > MaxCellTextLength || newText.Length > MaxCellTextLength)
                    throw new ArgumentException("cell text exceeds " + MaxCellTextLength + " characters at " + row + "," + column);
                textLength += expectedText.Length + newText.Length;
                if (textLength > MaxTextLength)
                    throw new ArgumentException("total expected and new text exceeds " + MaxTextLength + " characters");
                if (!IsPlainText(newText))
                    throw new ArgumentException("new_text must be plain text with LF line breaks and no native formatting or field escapes at " + row + "," + column);
                result.Add(new TableCellChange(row, column, expectedText, newText));
            }
            Changes = result.AsReadOnly();
        }

        public IReadOnlyList<TableCellChange> Changes { get; }
        public bool DryRun { get; }

        public static bool TryParse(JToken token, out TableWriteInput input, out string error)
        {
            input = null;
            error = null;
            try
            {
                input = new TableWriteInput(ReadObject(token, "params", "expected_document", "expected_fingerprint", "handle", "changes", "dry_run"));
                return true;
            }
            catch (ArgumentException ex)
            {
                error = ex.Message;
                return false;
            }
        }

        private static bool IsPlainText(string value)
        {
            if (value.Contains("%<") || value.Contains("%%")) return false;
            for (int i = 0; i < value.Length; i++)
            {
                char character = value[i];
                if (character == '\\' || character == '{' || character == '}' ||
                    (char.IsControl(character) && character != '\n')) return false;
                if (!char.IsSurrogate(character)) continue;
                if (!char.IsSurrogatePair(value, i)) return false;
                i++;
            }
            return true;
        }
    }
}
