using System;
using System.Linq;
using Bimwright.Dwg.Plugin.Layers;
using Bimwright.Dwg.Server.Tools;
using ModelContextProtocol.Server;
using Newtonsoft.Json.Linq;
using Xunit;
using static Bimwright.Dwg.Tests.McpSchemaAssertions;

namespace Bimwright.Dwg.Tests
{
    public sealed class LayerFrozenTests
    {
        private const string XrefLayer = "Подоснова|ЭС этап 2";

        [Fact]
        public void Default_preview_preserves_the_exact_XREF_name_and_detects_requested_changes()
        {
            var request = Request();
            Changes(request).Add(Change("ЭС этап 1", true, true));

            Assert.True(LayerFrozenInput.TryParse(request, out var input, out var error), error);
            Assert.True(input.DryRun);
            Assert.Equal(2, input.Changes.Count);
            Assert.Equal(1, input.WouldChangeCount);
            Assert.Equal(XrefLayer, input.Changes[0].Layer);
            Assert.False(input.Changes[0].ExpectedFrozen);
            Assert.True(input.Changes[0].NewFrozen);
        }

        [Fact]
        public void Explicit_apply_with_only_no_ops_does_not_request_a_write()
        {
            var request = Request();
            request["dry_run"] = false;
            Changes(request)[0]["new_frozen"] = false;

            Assert.True(LayerFrozenInput.TryParse(request, out var input, out var error), error);
            Assert.False(input.DryRun);
            Assert.Equal(0, input.WouldChangeCount);
        }

        [Theory]
        [InlineData("dry_run", "null")]
        [InlineData("dry_run", "\"false\"")]
        [InlineData("dry_run", "0")]
        [InlineData("expected_frozen", "\"false\"")]
        [InlineData("new_frozen", "1")]
        [InlineData("new_frozen", "null")]
        public void No_boolean_is_coerced(string name, string json)
        {
            var request = Request();
            if (name == "dry_run") request[name] = JToken.Parse(json);
            else Changes(request)[0][name] = JToken.Parse(json);

            Assert.False(LayerFrozenInput.TryParse(request, out var input, out var error));
            Assert.Null(input);
            Assert.Contains(name, error);
        }

        [Fact]
        public void Duplicate_case_aliases_are_rejected_before_native_access()
        {
            var request = Request();
            Changes(request).Add(Change(XrefLayer.ToUpperInvariant(), false, true));

            Assert.False(LayerFrozenInput.TryParse(request, out var input, out var error));
            Assert.Null(input);
            Assert.Contains("duplicate", error);
        }

        [Fact]
        public void A_full_DWG_path_and_nonempty_fingerprint_are_required()
        {
            var request = Request();
            request["expected_document"] = "SGP.dwg";
            Assert.False(LayerFrozenInput.TryParse(request, out _, out var error));
            Assert.Contains("expected_document", error);

            request = Request();
            request["expected_fingerprint"] = "00000000-0000-0000-0000-000000000000";
            Assert.False(LayerFrozenInput.TryParse(request, out _, out error));
            Assert.Contains("expected_fingerprint", error);
        }

        [Fact]
        public void SDK_exposes_typed_changes_and_defaults_to_preview()
        {
            var method = typeof(LayerFrozenTools).GetMethod(nameof(LayerFrozenTools.SetLayerFrozen));
            var tool = McpServerTool.Create(method, (object)null).ProtocolTool;
            Assert.Equal("dwg_set_layer_frozen", tool.Name);
            Assert.False(tool.Annotations.ReadOnlyHint);
            var properties = tool.InputSchema.GetProperty("properties");
            Assert.True(properties.GetProperty("dry_run").GetProperty("default").GetBoolean());
            var change = properties.GetProperty("changes").GetProperty("items");
            Assert.Equal(new[] { "expected_frozen", "layer", "new_frozen" },
                change.GetProperty("required").EnumerateArray().Select(value => value.GetString())
                    .OrderBy(value => value, StringComparer.Ordinal));
            AssertSchemaType(change.GetProperty("properties").GetProperty("new_frozen"), "boolean");
        }

        private static JObject Request() => new JObject
        {
            ["expected_document"] = @"C:\drawings\SGP.dwg",
            ["expected_fingerprint"] = "b606d2f2-e2aa-4141-bbc1-28d87a3d648f",
            ["changes"] = new JArray(Change(XrefLayer, false, true))
        };

        private static JObject Change(string layer, bool expected, bool target) => new JObject
        {
            ["layer"] = layer,
            ["expected_frozen"] = expected,
            ["new_frozen"] = target
        };

        private static JArray Changes(JObject request) => (JArray)request["changes"];
    }
}
