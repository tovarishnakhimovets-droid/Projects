using System;
using System.Globalization;
using System.Linq;
using Bimwright.Dwg.Plugin.Documents;
using Newtonsoft.Json.Linq;
using Xunit;

namespace Bimwright.Dwg.Tests
{
    public class CopyBetweenDocumentsInputTests
    {
        private const string SourceId = "1ac61c23-1e3e-446b-83c5-d11014d66a20";
        private const string TargetId = "9e25a79ceca6410fa094770af2f0d7b4";
        private const string Fingerprint = "{281D23C8-ABB8-C647-B7CA-540201132ACC}";

        [Fact]
        public void Normalizes_open_document_ids_and_defaults_to_dry_run()
        {
            var request = Request();
            Assert.True(CopyBetweenDocumentsInput.TryParse(request, out var input, out var error), error);
            Assert.Equal(Guid.Parse(SourceId).ToString("N"), input.SourceDocumentId);
            Assert.Equal(TargetId, input.TargetDocumentId);
            Assert.Equal(Guid.Parse(Fingerprint), input.SourceFingerprint);
            Assert.Equal(Guid.Parse(Fingerprint), input.TargetFingerprint);
            Assert.Equal(new[] { "1a", "2F" }, input.Handles);
            Assert.Equal(new long[] { 0x1a, 0x2f }, input.HandleValues);
            Assert.Equal("СГП 1", input.TargetLayout);
            Assert.Equal(0d, input.BasePoint.Z);
            Assert.Equal(3d, input.InsertionPoint.Z);
            Assert.Equal(1.25d, input.Scale);
            Assert.True(input.DryRun);

            request["dry_run"] = false;
            request["target_layout"] = "Model";
            Assert.True(CopyBetweenDocumentsInput.TryParse(request, out input, out error), error);
            Assert.False(input.DryRun);
            Assert.Equal("Model", input.TargetLayout);
        }

        [Fact]
        public void Refuses_the_same_open_document_in_either_id_format()
        {
            var request = Request();
            request["target_document_id"] = Guid.Parse(SourceId).ToString("N").ToUpperInvariant();
            Assert.False(CopyBetweenDocumentsInput.TryParse(request, out var input, out var error));
            Assert.Null(input);
            Assert.Contains("different open documents", error);
        }

        [Theory]
        [InlineData("source_document_id", "\"\"", "source_document_id")]
        [InlineData("target_fingerprint", "\"00000000-0000-0000-0000-000000000000\"", "target_fingerprint")]
        [InlineData("handles", "[]", "handles")]
        [InlineData("handles", "[\"0\"]", "positive hexadecimal")]
        [InlineData("handles", "[26]", "positive hexadecimal")]
        [InlineData("handles", "[\"A\", \"0a\"]", "repeats")]
        [InlineData("target_layout", "\" \"", "target_layout")]
        [InlineData("base_point", "{\"x\": 1}", "base_point")]
        [InlineData("base_point", "{\"x\": 1, \"y\": 2, \"z\": null}", "base_point")]
        [InlineData("insertion_point", "{\"x\": 1, \"y\": \"2\"}", "insertion_point")]
        [InlineData("insertion_point", "{\"x\": 1, \"y\": 2, \"ucs\": true}", "unknown field")]
        [InlineData("scale", "0", "finite positive")]
        [InlineData("scale", "-1", "finite positive")]
        [InlineData("scale", "\"2\"", "finite positive")]
        [InlineData("dry_run", "\"false\"", "Boolean")]
        [InlineData("save", "true", "unknown field")]
        public void Refuses_malformed_or_ambiguous_values(string field, string json, string expectedError)
        {
            var request = Request();
            request[field] = JToken.Parse(json);
            Assert.False(CopyBetweenDocumentsInput.TryParse(request, out var input, out var error));
            Assert.Null(input);
            Assert.Contains(expectedError, error);
        }

        [Fact]
        public void Bounds_handle_counts_and_refuses_nonfinite_coordinates_and_scale()
        {
            var request = Request();
            request["handles"] = new JArray(Enumerable.Range(1, CopyBetweenDocumentsInput.MaxHandles + 1)
                .Select(index => index.ToString("X", CultureInfo.InvariantCulture)));
            Assert.False(CopyBetweenDocumentsInput.TryParse(request, out _, out var error));
            Assert.Contains("1-200", error);
            request["handles"].Last.Remove();
            Assert.True(CopyBetweenDocumentsInput.TryParse(request, out _, out error), error);

            request["base_point"]["x"] = double.PositiveInfinity;
            Assert.False(CopyBetweenDocumentsInput.TryParse(request, out _, out error));
            Assert.Contains("finite", error);
            request["base_point"]["x"] = 1d;
            request["scale"] = double.NaN;
            Assert.False(CopyBetweenDocumentsInput.TryParse(request, out _, out error));
            Assert.Contains("finite", error);
        }

        private static JObject Request() => new JObject
        {
            ["source_document_id"] = SourceId,
            ["source_fingerprint"] = Fingerprint,
            ["target_document_id"] = TargetId,
            ["target_fingerprint"] = Fingerprint,
            ["handles"] = new JArray("1a", "2F"),
            ["target_layout"] = "СГП 1",
            ["base_point"] = new JObject { ["x"] = 1, ["y"] = 2 },
            ["insertion_point"] = new JObject { ["x"] = 30, ["y"] = 40, ["z"] = 3 },
            ["scale"] = 1.25
        };
    }
}
