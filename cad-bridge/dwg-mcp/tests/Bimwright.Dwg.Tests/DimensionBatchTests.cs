using System;
using System.Linq;
using System.Text.Json;
using Bimwright.Dwg.Plugin;
using Bimwright.Dwg.Plugin.Dimensions;
using Newtonsoft.Json.Linq;
using Xunit;

namespace Bimwright.Dwg.Tests
{
    public class DimensionBatchTests
    {
        private static DimensionBatchInput Request(params DimensionSpec[] items) => new DimensionBatchInput
        {
            expected_document = @"D:\test\план.dwg",
            expected_fingerprint = Guid.NewGuid().ToString(),
            expected_space_record = "*Model_Space",
            dimensions = items
        };

        private static DimensionSpec Chain() => new DimensionSpec
        {
            type = "linear",
            points = new[] { new[] { 0d, 0 }, new[] { 10d, 0 }, new[] { 25d, 0 } },
            dimension_line_point = new[] { 0d, 5 },
            layer = "Размеры",
            style_name = "ГОСТ"
        };

        [Fact]
        public void ExpandsOrderedChainAndPreservesSourceIndexes()
        {
            var aligned = Chain();
            aligned.type = "aligned";
            var input = Request(Chain(), aligned, new DimensionSpec
            {
                type = "angular", points = new[] { new[] { 0d, 0 }, new[] { 1d, 0 }, new[] { 0d, 1 } },
                dimension_line_point = new[] { 5d, 5 }
            });
            var wire = JObject.FromObject(input);
            wire.Remove("dry_run");
            var parsed = JsonSerializer.Deserialize<DimensionBatchInput>(wire.ToString());
            Assert.True(parsed.dry_run);
            var steps = parsed.Plan();
            Assert.Equal(5, steps.Count);
            Assert.Equal(new[] { 0, 0, 1, 1, 2 }, steps.Select(s => s.Index));
            Assert.Equal(new[] { 0, 1, 0, 1, 0 }, steps.Select(s => s.Segment));
            Assert.Equal(10, steps[1].Start.X);
            Assert.Equal(25, steps[1].End.X);
            Assert.Equal("ГОСТ", steps[1].Spec.style_name);
            Assert.Equal(1, steps[4].Start.X);
            Assert.Equal(1, steps[4].End.Y);
        }

        [Theory]
        [InlineData("radius")]
        [InlineData("diameter")]
        public void RadialKindsRequireOnlySourceAndPlacement(string type)
        {
            var item = new DimensionSpec { type = type, entity_handle = "1AC", dimension_line_point = new[] { 10d, 5 } };
            Assert.Single(Request(item).Plan());
            item.points = Chain().points;
            Assert.Throws<ArgumentException>(() => Request(item).Plan());
            item.points = null;
            item.entity_handle = "0";
            Assert.Throws<ArgumentException>(() => Request(item).Plan());
        }

        [Fact]
        public void InvalidFinalItemStopsWholePlan()
        {
            var last = Chain();
            last.rotation = 90;
            Assert.Contains("dimensions[1]", Assert.Throws<ArgumentException>(() => Request(Chain(), last).Plan()).Message);
            last.rotation = null;
            last.type = "angular";
            Assert.Throws<ArgumentException>(() => Request(last).Plan());
            last.type = "aligned";
            last.points[2] = new[] { 2d, 0, 1 };
            Assert.Throws<ArgumentException>(() => Request(last).Plan());
            last.points[2] = new[] { double.NaN, 0 };
            Assert.Throws<ArgumentException>(() => Request(last).Plan());
        }

        [Fact]
        public void BoundsExpandedCountAndGuardsIdentity()
        {
            var chain = Chain();
            chain.points = Enumerable.Range(0, 201).Select(x => new[] { (double)x, 0 }).ToArray();
            Assert.Equal(200, Request(chain).Plan().Count);
            Assert.Throws<ArgumentException>(() => Request(chain, Chain()).Plan());
            var request = Request(Chain());
            request.expected_space_record = "";
            Assert.Throws<ArgumentException>(() => request.Plan());
            request = Request(Chain());
            request.expected_fingerprint = Guid.Empty.ToString();
            Assert.Throws<ArgumentException>(() => request.Plan());
            request = Request(Chain());
            request.expected_document = "relative.dwg";
            Assert.Throws<ArgumentException>(() => request.Plan());
        }

        [Fact]
        public void PreviewRequiresNoWriteLockAndNestedBatchesAreRefused()
        {
            const string command = "create_dimension";
            Assert.True(DocumentRoutingPolicy.UsesReadLock(command, new JObject()));
            Assert.True(DocumentRoutingPolicy.UsesReadLock(command, new JObject { ["dry_run"] = true }));
            Assert.False(DocumentRoutingPolicy.UsesReadLock(command, new JObject { ["dry_run"] = false }));
            Assert.True(DocumentRoutingPolicy.RequiresStandaloneDocumentRequest(command));
            Assert.NotNull(DocumentRoutingPolicy.ValidateCommandTarget(command, false));
        }
    }
}
