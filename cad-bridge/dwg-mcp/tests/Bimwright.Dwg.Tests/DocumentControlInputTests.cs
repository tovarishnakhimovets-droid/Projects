using Bimwright.Dwg.Plugin;
using Newtonsoft.Json.Linq;
using Xunit;

namespace Bimwright.Dwg.Tests
{
    public sealed class DocumentControlInputTests
    {
        private const string DocumentId = "b606d2f2e2aa4141bbc128d87a3d648f";

        [Theory]
        [InlineData(@"Z:\Проекты\План.dwg", @"Z:\Проекты\План.dwg")]
        [InlineData("D:/Проекты/старые/../План.DWG", @"D:\Проекты\План.DWG")]
        [InlineData("//mss/work/Проекты/./СГП.dwg", @"\\mss\work\Проекты\СГП.dwg")]
        public void Open_defaults_to_read_only_and_normalizes_paths(string path, string expected)
        {
            var request = new JObject { ["document_path"] = path };
            Assert.True(DocumentControlInput.TryParseOpen(request, out var actual, out var readOnly, out var error), error);
            Assert.Equal(expected, actual);
            Assert.True(readOnly);
        }

        [Fact]
        public void Explicit_false_requests_a_writable_open()
        {
            var request = new JObject { ["document_path"] = @"D:\План.dwg", ["read_only"] = false };
            Assert.True(DocumentControlInput.TryParseOpen(request, out _, out var readOnly, out var error), error);
            Assert.False(readOnly);
        }

        [Theory]
        [InlineData("План.dwg")]
        [InlineData(@"D:План.dwg")]
        [InlineData(@"\План.dwg")]
        [InlineData(@"D:\План.dxf")]
        [InlineData(@"D:\A\*.dwg")]
        [InlineData(@"D:\План.dwg:extra.dwg")]
        [InlineData("D:\\invalid\npath.dwg")]
        [InlineData(@"D:\NUL.plan.dwg")]
        [InlineData(@"D:\LPT¹.dwg")]
        [InlineData(@"\\?\D:\План.dwg")]
        [InlineData(@"\\.\D:\План.dwg")]
        [InlineData(@"\\\mss\work\План.dwg")]
        [InlineData(@"\\mss\\План.dwg")]
        [InlineData(@"\\mss\work.dwg")]
        [InlineData(@"\\mss\..\План.dwg")]
        public void Open_rejects_non_files_and_ambiguous_names(string path)
        {
            var request = new JObject { ["document_path"] = path };
            Assert.False(DocumentControlInput.TryParseOpen(request, out var actual, out var readOnly, out var error));
            Assert.Null(actual);
            Assert.True(readOnly);
            Assert.Contains("document_path", error);
        }

        [Theory]
        [InlineData("null")]
        [InlineData("0")]
        [InlineData("\"false\"")]
        public void Open_rejects_nonboolean_read_only(string value)
        {
            var request = new JObject { ["document_path"] = @"D:\План.dwg", ["read_only"] = JToken.Parse(value) };
            Assert.False(DocumentControlInput.TryParseOpen(request, out _, out var readOnly, out var error));
            Assert.True(readOnly);
            Assert.Contains("read_only", error);
        }

        [Theory]
        [InlineData(DocumentId)]
        [InlineData("B606D2F2-E2AA-4141-BBC1-28D87A3D648F")]
        public void Activate_normalizes_document_IDs(string id)
        {
            var request = new JObject { ["document_id"] = id };
            Assert.True(DocumentControlInput.TryParseActivate(request, out var actual, out var error), error);
            Assert.Equal(DocumentId, actual);
        }

        [Theory]
        [InlineData(null)]
        [InlineData("00000000-0000-0000-0000-000000000000")]
        [InlineData(@"D:\План.dwg")]
        public void Activate_requires_a_specific_document_ID(string id)
        {
            var request = new JObject { ["document_id"] = id };
            Assert.False(DocumentControlInput.TryParseActivate(request, out var actual, out var error));
            Assert.Null(actual);
            Assert.Contains("document_id", error);
        }

        [Fact]
        public void Both_contracts_reject_other_fields()
        {
            var open = new JObject { ["document_path"] = @"D:\План.dwg", ["activate"] = true };
            Assert.False(DocumentControlInput.TryParseOpen(open, out _, out _, out var error));
            Assert.Contains("activate", error);
            var activate = new JObject { ["document_id"] = DocumentId, ["document_path"] = @"D:\План.dwg" };
            Assert.False(DocumentControlInput.TryParseActivate(activate, out _, out error));
            Assert.Contains("document_path", error);
        }
    }
}
