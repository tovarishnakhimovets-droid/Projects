// Modified by the CAD team (2026-10-09): text/style tools; see cad-bridge/docs/TOOLS.md#text.
using System;
using System.Reflection;
using Bimwright.Dwg.Plugin;
using Newtonsoft.Json.Linq;
using Xunit;

namespace Bimwright.Dwg.Tests
{
    public class AnnotationSchemaTests
    {
        [Theory]
        [InlineData("CreateText", "create_text", "{\"text\":\"Room 101\",\"position\":{\"x\":0,\"y\":0},\"height\":2.5,\"rotation\":0,\"layer\":\"A-TEXT\"}")]
        [InlineData("CreateText", "create_text", "{\"text\":\"Т1\",\"position\":{\"x\":0,\"y\":0},\"text_style\":\"GOST TYPE A\",\"width_factor\":0.8,\"color_index\":256}")]
        [InlineData("CreateMText", "create_mtext", "{\"text\":\"General notes\",\"location\":{\"x\":1,\"y\":2},\"width\":80,\"height\":2.5,\"rotation\":15,\"layer\":\"A-NOTE\"}")]
        [InlineData("CreateLeader", "create_leader", "{\"points\":[{\"x\":0,\"y\":0},{\"x\":5,\"y\":5}],\"text\":\"Note\",\"layer\":\"A-ANNO\"}")]
        [InlineData("GetExcelOleStatus", "get_excel_ole_status", "{\"job_id\":\"11111111111111111111111111111111\"}")]
        public void Validate_AnnotationSchemasAcceptValidShapes(
            string schemaName,
            string commandName,
            string json)
        {
            var schema = GetCommandSchema(schemaName);

            AssertValid(commandName, JObject.Parse(json), schema);
        }

        [Theory]
        [InlineData("CreateText", "create_text", "text")]
        [InlineData("CreateText", "create_text", "position")]
        [InlineData("CreateMText", "create_mtext", "text")]
        [InlineData("CreateMText", "create_mtext", "location")]
        [InlineData("CreateLeader", "create_leader", "points")]
        [InlineData("InsertExcelOle", "insert_excel_ole", "expected_document")]
        [InlineData("InsertExcelOle", "insert_excel_ole", "expected_fingerprint")]
        [InlineData("InsertExcelOle", "insert_excel_ole", "clipboard_sequence")]
        [InlineData("InsertExcelOle", "insert_excel_ole", "clipboard_owner")]
        [InlineData("InsertExcelOle", "insert_excel_ole", "excel_pid")]
        [InlineData("InsertExcelOle", "insert_excel_ole", "insertion_point")]
        [InlineData("InsertExcelOle", "insert_excel_ole", "max_width")]
        [InlineData("InsertExcelOle", "insert_excel_ole", "max_height")]
        [InlineData("GetExcelOleStatus", "get_excel_ole_status", "job_id")]
        public void Validate_AnnotationSchemasRequireContractFields(
            string schemaName,
            string commandName,
            string fieldName)
        {
            var schema = GetCommandSchema(schemaName);
            var parameters = ValidParameters(commandName);
            parameters.Remove(fieldName);

            AssertMissingRequiredField(commandName, parameters, schema, fieldName);
        }

        [Theory]
        [InlineData("text_style", "1")]
        [InlineData("width_factor", "\"0.8\"")]
        public void CreateText_schema_rejects_wrong_appearance_token_types(string field, string json)
        {
            var parameters = ValidParameters("create_text");
            parameters[field] = JToken.Parse(json);
            var result = SchemaValidator.Validate("create_text", parameters, GetCommandSchema("CreateText"));
            Assert.False(result.Ok);
            Assert.Contains(field, result.Error);
        }

        [Theory]
        [InlineData("InsertExcelOle", "insert_excel_ole", "clipboard_sequence", "1.5")]
        [InlineData("InsertExcelOle", "insert_excel_ole", "clipboard_owner", "1234")]
        [InlineData("InsertExcelOle", "insert_excel_ole", "excel_pid", "\"1234\"")]
        [InlineData("InsertExcelOle", "insert_excel_ole", "insertion_point", "{\"x\":0,\"y\":0,\"z\":0}")]
        [InlineData("InsertExcelOle", "insert_excel_ole", "max_width", "\"100\"")]
        [InlineData("InsertExcelOle", "insert_excel_ole", "max_height", "\"50\"")]
        [InlineData("InsertExcelOle", "insert_excel_ole", "layer", "1")]
        [InlineData("InsertExcelOle", "insert_excel_ole", "dry_run", "\"false\"")]
        [InlineData("GetExcelOleStatus", "get_excel_ole_status", "job_id", "1")]
        public void ExcelOle_schemas_reject_wrong_token_types(string schema, string command, string field, string json)
        {
            var parameters = ValidParameters(command);
            parameters[field] = JToken.Parse(json);
            var result = SchemaValidator.Validate(command, parameters, GetCommandSchema(schema));
            Assert.False(result.Ok);
            Assert.Contains(field, result.Error);
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void Insert_schema_accepts_automatic_placement_with_optional_layer(bool dryRun)
        {
            var parameters = ValidParameters("insert_excel_ole");
            AssertValid("insert_excel_ole", parameters, GetCommandSchema("InsertExcelOle"));
            parameters["dry_run"] = dryRun;
            parameters["layer"] = "A-TABLE";
            AssertValid("insert_excel_ole", parameters, GetCommandSchema("InsertExcelOle"));
        }

        private static CommandSchema GetCommandSchema(string name)
        {
            var field = typeof(CommandSchemas).GetField(name, BindingFlags.Public | BindingFlags.Static);
            Assert.True(field != null, $"CommandSchemas.{name} is missing.");

            var schema = field.GetValue(null) as CommandSchema;
            Assert.True(schema != null, $"CommandSchemas.{name} must be a CommandSchema.");
            return schema;
        }

        private static void AssertValid(string commandName, JToken parameters, CommandSchema schema)
        {
            var result = SchemaValidator.Validate(commandName, parameters, schema);

            Assert.True(result.Ok, result.Error);
        }

        private static void AssertMissingRequiredField(
            string commandName,
            JObject parameters,
            CommandSchema schema,
            string fieldName)
        {
            var result = SchemaValidator.Validate(commandName, parameters, schema);

            Assert.False(result.Ok);
            Assert.Contains(fieldName, result.Error);
        }

        private static JObject ValidParameters(string commandName)
        {
            switch (commandName)
            {
                case "create_text":
                    return JObject.Parse("{\"text\":\"Room 101\",\"position\":{\"x\":0,\"y\":0}}");
                case "create_mtext":
                    return JObject.Parse("{\"text\":\"General notes\",\"location\":{\"x\":1,\"y\":2}}");
                case "create_leader":
                    return JObject.Parse("{\"points\":[{\"x\":0,\"y\":0},{\"x\":5,\"y\":5}]}");
                case "insert_excel_ole":
                    return new JObject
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
                case "get_excel_ole_status":
                    return new JObject { ["job_id"] = "11111111111111111111111111111111" };
                default:
                    throw new ArgumentOutOfRangeException(nameof(commandName), commandName, "Unknown annotation command.");
            }
        }
    }
}
