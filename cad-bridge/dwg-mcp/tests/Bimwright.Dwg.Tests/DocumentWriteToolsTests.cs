using System;
using System.Threading.Tasks;
using Bimwright.Dwg.Plugin.Drawing;
using Bimwright.Dwg.Server;
using Bimwright.Dwg.Server.Tools;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Xunit;

namespace Bimwright.Dwg.Tests
{
    public class DocumentWriteToolsTests
    {
        private const string DocumentId = "1ac61c231e3e446b83c5d11014d66a20";
        private const string Path = @"C:\Projects\СГП.dwg";
        private static readonly string ExpectedPath = DrawingIdentityPolicy.NormalizeDwgPath(Path);

        [Fact]
        public async Task Activate_switches_mcp_to_follow_active_only_after_the_native_receipt()
        {
            var selection = Pinned();
            var response = new TaskCompletionSource<string>();
            var call = DocumentWriteTools.ChangeDocumentCore(null, DocumentId, () => response.Task,
                target => selection = target);

            Assert.NotNull(selection.DocumentId);
            var receipt = Success(new JObject
            {
                ["document_id"] = Guid.Parse(DocumentId).ToString("D").ToUpperInvariant(),
                ["is_active"] = true
            });
            response.SetResult(receipt);

            Assert.Equal(receipt, await call);
            Assert.Same(DocumentRequestTarget.FollowActive, selection);
        }

        [Fact]
        public async Task Open_confirms_path_with_windows_case_and_slash_rules()
        {
            var selection = Pinned();
            var receipt = Success(new JObject
            {
                ["document_id"] = DocumentId,
                ["document_path"] = "c:/projects/сгп.dwg",
                ["is_active"] = true
            });
            var returned = await DocumentWriteTools.ChangeDocumentCore(ExpectedPath, null, () => Task.FromResult(receipt),
                target => selection = target);

            Assert.Equal(receipt, returned);
            Assert.Same(DocumentRequestTarget.FollowActive, selection);
        }

        [Theory]
        [InlineData("null")]
        [InlineData("malformed response")]
        [InlineData("{\"ok\":true,\"result\":{}}")]
        [InlineData("{\"ok\":true,\"result\":{\"document\":{\"is_active\":\"true\"}}}")]
        [InlineData("{\"ok\":true,\"result\":{\"document\":{\"is_active\":true,\"document_id\":\"00000000000000000000000000000001\"}}}")]
        public async Task Activate_preserves_mcp_pin_when_native_success_is_unverified(string receipt)
        {
            var pinned = Pinned();
            var selection = pinned;
            var result = await DocumentWriteTools.ChangeDocumentCore(null, DocumentId, () => Task.FromResult(receipt),
                target => selection = target);

            Assert.False(JObject.Parse(result).Value<bool>("ok"));
            Assert.Same(pinned, selection);
        }

        [Fact]
        public async Task Open_preserves_mcp_pin_when_plugin_confirms_a_different_path()
        {
            var pinned = Pinned();
            var selection = pinned;
            var receipt = Success(new JObject
            {
                ["document_id"] = DocumentId,
                ["document_path"] = @"C:\Another folder\СГП.dwg",
                ["is_active"] = true
            });
            var result = await DocumentWriteTools.ChangeDocumentCore(ExpectedPath, null, () => Task.FromResult(receipt),
                target => selection = target);

            Assert.False(JObject.Parse(result).Value<bool>("ok"));
            Assert.Same(pinned, selection);
        }

        [Fact]
        public async Task Native_refusal_is_returned_unchanged_and_preserves_mcp_pin()
        {
            var pinned = Pinned();
            var selection = pinned;
            const string refusal = "{\"id\":\"abc\",\"ok\":false,\"error\":\"AutoCAD is busy\"}";
            var result = await DocumentWriteTools.ChangeDocumentCore(ExpectedPath, null, () => Task.FromResult(refusal),
                target => selection = target);

            Assert.Equal(refusal, result);
            Assert.Same(pinned, selection);
        }

        private static DocumentRequestTarget Pinned()
        {
            Assert.True(DocumentRequestTarget.TryCreate("716f9282cc574db9b6fd7e289902b961", out var target, out var error), error);
            return target;
        }

        private static string Success(JObject descriptor)
            => JsonConvert.SerializeObject(new { ok = true, result = new { document = descriptor } });
    }
}
