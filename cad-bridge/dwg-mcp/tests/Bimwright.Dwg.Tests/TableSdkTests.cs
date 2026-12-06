using System;
using System.Linq;
using System.Threading.Tasks;
using Bimwright.Dwg.Plugin;
using Bimwright.Dwg.Plugin.Tables;
using Bimwright.Dwg.Server.Tools;
using ModelContextProtocol.Server;
using Newtonsoft.Json.Linq;
using Xunit;
using static Bimwright.Dwg.Tests.McpSchemaAssertions;

namespace Bimwright.Dwg.Tests
{
    public sealed class TableSdkTests
    {
        [Fact]
        public void Insert_schema_requires_clipboard_ticket_and_placement_and_defaults_to_dry_run()
        {
            var tool = McpServerTool.Create(typeof(AnnotationTools).GetMethod(nameof(AnnotationTools.InsertExcelOle)), (object)null).ProtocolTool;
            Assert.Equal("dwg_insert_excel_ole", tool.Name);
            var schema = tool.InputSchema;
            Assert.Equal(new[] { "clipboard_owner", "clipboard_sequence", "excel_pid", "expected_document",
                "expected_fingerprint", "insertion_point", "max_height", "max_width" },
                schema.GetProperty("required").EnumerateArray().Select(p => p.GetString()).OrderBy(name => name, StringComparer.Ordinal));
            var properties = schema.GetProperty("properties");
            Assert.Equal(new[] { "clipboard_owner", "clipboard_sequence", "dry_run", "excel_pid", "expected_document",
                "expected_fingerprint", "insertion_point", "layer", "max_height", "max_width" },
                properties.EnumerateObject().Select(p => p.Name).OrderBy(name => name, StringComparer.Ordinal));
            AssertSchemaType(properties.GetProperty("expected_document"), "string", allowNull: true);
            AssertSchemaType(properties.GetProperty("expected_fingerprint"), "string", allowNull: true);
            AssertSchemaType(properties.GetProperty("clipboard_sequence"), "integer");
            AssertSchemaType(properties.GetProperty("clipboard_owner"), "string", allowNull: true);
            AssertSchemaType(properties.GetProperty("excel_pid"), "integer");
            AssertSchemaType(properties.GetProperty("insertion_point"), "array", allowNull: true);
            AssertSchemaType(properties.GetProperty("insertion_point").GetProperty("items"), "number");
            AssertSchemaType(properties.GetProperty("max_width"), "number");
            AssertSchemaType(properties.GetProperty("max_height"), "number");
            AssertSchemaType(properties.GetProperty("layer"), "string", allowNull: true);
            AssertSchemaType(properties.GetProperty("dry_run"), "boolean");
            Assert.True(properties.GetProperty("dry_run").GetProperty("default").GetBoolean());
            Assert.False(tool.Annotations.ReadOnlyHint);
            Assert.False(tool.Annotations.IdempotentHint);
        }

        [Theory]
        [InlineData("expected_document", "\"relative.dwg\"")]
        [InlineData("expected_fingerprint", "\"not-a-guid\"")]
        [InlineData("clipboard_sequence", "0")]
        [InlineData("clipboard_sequence", "-1")]
        [InlineData("clipboard_sequence", "4294967296")]
        [InlineData("clipboard_owner", "\"not-a-window\"")]
        [InlineData("clipboard_owner", "\"0x0\"")]
        [InlineData("excel_pid", "0")]
        [InlineData("excel_pid", "-1")]
        [InlineData("insertion_point", "null")]
        [InlineData("insertion_point", "[]")]
        [InlineData("insertion_point", "[10,20]")]
        [InlineData("insertion_point", "[10,20,0,1]")]
        [InlineData("insertion_point", "[NaN,20,0]")]
        [InlineData("insertion_point", "[10,Infinity,0]")]
        [InlineData("max_width", "0")]
        [InlineData("max_width", "-1")]
        [InlineData("max_width", "NaN")]
        [InlineData("max_height", "0")]
        [InlineData("max_height", "-1")]
        [InlineData("max_height", "Infinity")]
        public async Task Invalid_insert_is_refused_before_transport_in_both_modes(string field, string json)
        {
            var request = ValidInsert();
            request[field] = JToken.Parse(json);
            var original = request.DeepClone();
            Assert.False(ExcelOleInput.TryParse(request, out var input, out var error));
            Assert.Null(input);
            Assert.Contains(field, error);
            Assert.True(JToken.DeepEquals(original, request));
            foreach (bool dryRun in new[] { true, false })
            {
                var point = request["insertion_point"]?.Type == JTokenType.Null
                    ? null : request["insertion_point"].ToObject<double[]>();
                var reply = JObject.Parse(await AnnotationTools.InsertExcelOle(
                    expected_document: request.Value<string>("expected_document"),
                    expected_fingerprint: request.Value<string>("expected_fingerprint"),
                    clipboard_sequence: request.Value<long>("clipboard_sequence"),
                    clipboard_owner: request.Value<string>("clipboard_owner"),
                    excel_pid: request.Value<int>("excel_pid"),
                    insertion_point: point,
                    max_width: request.Value<double>("max_width"),
                    max_height: request.Value<double>("max_height"),
                    dry_run: dryRun));
                Assert.False((bool)reply["ok"]);
                Assert.Contains(field, (string)reply["error"]);
            }
        }

        [Theory]
        [InlineData(1L)]
        [InlineData(4294967295L)]
        public void Valid_clipboard_ticket_preserves_unsigned_sequence_and_lower_left_WCS(long sequence)
        {
            var request = ValidInsert();
            request["clipboard_sequence"] = sequence;
            request["insertion_point"] = new JArray(-10.5, -20.25, 3);
            var original = request.DeepClone();
            Assert.True(ExcelOleInput.TryParse(request, out var input, out var error), error);
            Assert.Equal((uint)sequence, input.ClipboardSequence);
            Assert.Equal(0x1234L, input.ClipboardOwner);
            Assert.Equal(1234, input.ExcelPid);
            Assert.Equal(new[] { -10.5, -20.25, 3 }, input.InsertionPoint);
            Assert.Equal(100d, input.MaxWidth);
            Assert.Equal(50d, input.MaxHeight);
            Assert.True(input.DryRun);
            Assert.Null(input.Layer);
            Assert.True(JToken.DeepEquals(original, request));
            input.InsertionPoint[0] = 999;
            Assert.True(JToken.DeepEquals(original, request));
        }

        [Theory]
        [InlineData("true", true)]
        [InlineData("false", false)]
        [InlineData("null", true)]
        public void Explicit_dry_run_and_layer_survive_parsing_without_modifying_the_request(string json, bool expected)
        {
            var request = ValidInsert();
            request["dry_run"] = JToken.Parse(json);
            request["layer"] = "A-TABLE";
            var original = request.DeepClone();
            Assert.True(ExcelOleInput.TryParse(request, out var input, out var error), error);
            Assert.Equal(expected, input.DryRun);
            Assert.Equal("A-TABLE", input.Layer);
            Assert.True(JToken.DeepEquals(original, request));
        }

        [Theory]
        [InlineData("clipboard_sequence", "1.5")]
        [InlineData("clipboard_sequence", "\"123\"")]
        [InlineData("excel_pid", "2147483648")]
        [InlineData("excel_pid", "1234.5")]
        [InlineData("clipboard_owner", "\"1234\"")]
        [InlineData("clipboard_owner", "\"0x8000000000000000\"")]
        [InlineData("insertion_point", "[10,\"20\",0]")]
        [InlineData("insertion_point", "[10,null,0]")]
        [InlineData("max_width", "\"100\"")]
        [InlineData("layer", "\" \"")]
        [InlineData("layer", "1")]
        [InlineData("dry_run", "\"false\"")]
        [InlineData("workbook", "\"C:/test.xlsx\"")]
        [InlineData("range", "\"A1:B5\"")]
        [InlineData("linked", "true")]
        public void Shared_parser_refuses_ambiguous_or_unknown_parameters(string field, string json)
        {
            var request = ValidInsert();
            request[field] = JToken.Parse(json);
            Assert.False(ExcelOleInput.TryParse(request, out var input, out var error));
            Assert.Null(input);
            Assert.Contains(field, error);
        }

        [Fact]
        public void Shared_parser_refuses_a_bounding_area_that_overflows_finite_WCS()
        {
            var request = ValidInsert();
            request["insertion_point"] = new JArray(double.MaxValue, 0, 0);
            request["max_width"] = double.MaxValue;
            Assert.False(ExcelOleInput.TryParse(request, out var input, out var error));
            Assert.Null(input);
            Assert.Contains("max_width", error);
        }

        [Fact]
        public async Task Invalid_status_id_is_refused_before_transport()
        {
            var reply = JObject.Parse(await TableQueryTools.GetExcelOleStatus("not-a-job-id"));
            Assert.False((bool)reply["ok"]);
            Assert.Contains("job_id", (string)reply["error"]);
        }

        [Fact]
        public void Status_schema_requires_only_job_identity_and_is_read_only()
        {
            var tool = McpServerTool.Create(typeof(TableQueryTools).GetMethod(nameof(TableQueryTools.GetExcelOleStatus)), (object)null).ProtocolTool;
            Assert.Equal("dwg_get_excel_ole_status", tool.Name);
            var required = Assert.Single(tool.InputSchema.GetProperty("required").EnumerateArray());
            Assert.Equal("job_id", required.GetString());
            var property = Assert.Single(tool.InputSchema.GetProperty("properties").EnumerateObject());
            Assert.Equal("job_id", property.Name);
            AssertSchemaType(property.Value, "string", allowNull: true);
            Assert.True(tool.Annotations.ReadOnlyHint);
            Assert.True(tool.Annotations.IdempotentHint);
        }

        [Theory]
        [InlineData("{}")]
        [InlineData("{\"dry_run\":true}")]
        [InlineData("{\"dry_run\":false}")]
        public void Insert_preflight_and_queueing_use_the_active_target_and_read_lock(string parameters)
        {
            const string command = "insert_excel_ole";
            Assert.True(DocumentRoutingPolicy.UsesReadLock(command, JObject.Parse(parameters)));
            Assert.False(DocumentRoutingPolicy.IsInactiveReadCommand(command));
            Assert.NotNull(DocumentRoutingPolicy.ValidateCommandTarget(command, false));
            Assert.Null(DocumentRoutingPolicy.ValidateCommandTarget(command, true));
        }

        [Fact]
        public void Reader_is_read_only_but_requires_active_target_and_read_lock()
        {
            var tool = McpServerTool.Create(typeof(TableQueryTools).GetMethod(nameof(TableQueryTools.ReadTable)), (object)null).ProtocolTool;
            Assert.True(tool.Annotations.ReadOnlyHint);
            Assert.True(tool.Annotations.IdempotentHint);
            Assert.True(DocumentRoutingPolicy.UsesReadLock("read_table"));
            Assert.False(DocumentRoutingPolicy.IsInactiveReadCommand("read_table"));
            Assert.NotNull(DocumentRoutingPolicy.ValidateCommandTarget("read_table", false));
            Assert.Null(DocumentRoutingPolicy.ValidateCommandTarget("read_table", true));
        }

        [Fact]
        public void Read_ranges_are_inclusive_absolute_indices_and_bounded()
        {
            var request = TableIdentity();
            Assert.True(TableReadInput.TryParse(request, out var whole, out _));
            Assert.Null(whole.Range);

            request["range"] = JObject.Parse("{start_row:3,start_column:0,end_row:16,end_column:4}");
            Assert.True(TableReadInput.TryParse(request, out var subset, out var error), error);
            Assert.Equal(3, subset.Range.StartRow);
            Assert.Equal(16, subset.Range.EndRow);
            Assert.Equal(0, subset.Range.StartColumn);
            Assert.Equal(4, subset.Range.EndColumn);

            request["range"]["start_row"] = 17;
            Assert.False(TableReadInput.TryParse(request, out _, out _));
            request["range"]["start_row"] = 0;
            request["range"]["end_column"] = 10000;
            Assert.False(TableReadInput.TryParse(request, out _, out _));
        }

        [Fact]
        public void Write_contract_preserves_exact_text_and_rejects_duplicate_cells()
        {
            var request = TableIdentity();
            var edit = new JObject { ["row"] = 3, ["column"] = 0, ["expected_text"] = "  Кириллица ", ["new_text"] = "" };
            var changes = new JArray(edit);
            request["changes"] = changes;
            Assert.True(TableWriteInput.TryParse(request, out var preview, out var error), error);
            Assert.True(preview.DryRun);
            Assert.Equal("  Кириллица ", preview.Changes[0].ExpectedText);
            Assert.Empty(preview.Changes[0].NewText);
            Assert.True(DocumentRoutingPolicy.UsesReadLock("write_table_cells", request));

            request["dry_run"] = false;
            Assert.True(TableWriteInput.TryParse(request, out var write, out error), error);
            Assert.False(write.DryRun);
            Assert.False(DocumentRoutingPolicy.UsesReadLock("write_table_cells", request));

            changes.Add(edit.DeepClone());
            Assert.False(TableWriteInput.TryParse(request, out _, out error));
            Assert.Contains("duplicate", error);
        }

        private static JObject TableIdentity() => new JObject
        {
            ["expected_document"] = "D:/test.dwg",
            ["expected_fingerprint"] = "11111111-1111-1111-1111-111111111111",
            ["handle"] = "12C2"
        };

        private static JObject ValidInsert() => new JObject
        {
            ["expected_document"] = "D:/test.dwg",
            ["expected_fingerprint"] = "11111111-1111-1111-1111-111111111111",
            ["clipboard_sequence"] = 123,
            ["clipboard_owner"] = "0x1234",
            ["excel_pid"] = 1234,
            ["insertion_point"] = new JArray(10, 20, 0),
            ["max_width"] = 100,
            ["max_height"] = 50
        };
    }
}
