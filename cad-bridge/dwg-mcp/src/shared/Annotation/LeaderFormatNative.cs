using System;
using System.Linq;
using Autodesk.AutoCAD.DatabaseServices;

namespace Bimwright.Dwg.Plugin.Annotation
{
    internal static class LeaderFormatNative
    {
        private const int MaxBranches = 64;

        internal static LeaderFormatSnapshot Describe(MLeader leader)
        {
            try { return Capture(leader, out _, out _); }
            catch (ArgumentException) { return null; }
            catch (Autodesk.AutoCAD.Runtime.Exception) { return null; }
        }

        internal static void Apply(MLeader leader, LeaderFormatOptions options)
        {
            if (options == null) return;
            if (leader.ContentType == ContentType.NoneContent)
            {
                Require(!options.RequiresText, "attachment and underline require MLeader text");
                var clusters = leader.GetLeaderIndexes().Cast<int>().OrderBy(index => index).ToArray();
                var landing = options.LandingEnabled ?? leader.EnableLanding;
                var dogleg = options.LandingEnabled ?? leader.EnableDogleg;
                var length = options.LandingLength ?? leader.DoglegLength;
                var lengths = clusters.Select(index => options.LandingLength ?? leader.GetDoglegLength(index)).ToArray();
                SetLanding(leader, clusters, landing, dogleg, length, lengths);
                VerifyLanding(leader, clusters, landing, dogleg, length, lengths);
                return;
            }
            Prepare(leader, options).Apply(leader);
        }

        internal static Plan Prepare(MLeader leader, LeaderFormatOptions options)
        {
            var before = Capture(leader, out var clusters, out _);
            var after = Capture(leader, out _, out _);
            if (options != null)
            {
                after.landing_enabled = options.LandingEnabled ?? before.landing_enabled;
                after.dogleg_enabled = options.LandingEnabled ?? before.dogleg_enabled;
                if (options.LandingLength.HasValue)
                {
                    after.landing_length = options.LandingLength.Value;
                    after.dogleg_lengths = clusters.Select(_ => after.landing_length).ToArray();
                }
                after.left_attachment = ResolveAttachment(before.left_attachment, options.LeftAttachment, options.Underline, "left");
                after.right_attachment = ResolveAttachment(before.right_attachment, options.RightAttachment, options.Underline, "right");
                if (options.Underline == false)
                    after.text = LeaderFormatOptions.StripUnderline(before.text);
            }
            return new Plan(before, after, clusters);
        }

        internal static bool SameGeometry(LeaderFormatSnapshot expected, LeaderFormatSnapshot actual)
        {
            return expected.landing_enabled == actual.landing_enabled && expected.dogleg_enabled == actual.dogleg_enabled &&
                expected.landing_length == actual.landing_length && expected.left_attachment == actual.left_attachment &&
                expected.right_attachment == actual.right_attachment &&
                expected.dogleg_lengths.SequenceEqual(actual.dogleg_lengths) &&
                expected.arrow_points.Length == actual.arrow_points.Length &&
                expected.arrow_points.Zip(actual.arrow_points, (left, right) => left.SequenceEqual(right)).All(equal => equal);
        }

        private static LeaderFormatSnapshot Capture(MLeader leader, out int[] clusters, out int[] lines)
        {
            Require(leader != null && leader.GetType() == typeof(MLeader) && leader.ContentType == ContentType.MTextContent,
                "target must be a native MLeader with MText");
            Require(leader.TextAttachmentDirection == TextAttachmentDirection.AttachmentHorizontal,
                "this formatting operation requires horizontal MLeader attachment");
            Require(leader.LeaderCount > 0 && leader.LeaderCount <= MaxBranches &&
                leader.LeaderLineCount > 0 && leader.LeaderLineCount <= MaxBranches,
                "MLeader must contain between 1 and 64 leader branches");

            clusters = leader.GetLeaderIndexes().Cast<int>().OrderBy(index => index).ToArray();
            lines = clusters.SelectMany(index => leader.GetLeaderLineIndexes(index).Cast<int>().OrderBy(line => line)).ToArray();
            Require(clusters.Length == leader.LeaderCount && lines.Length == leader.LeaderLineCount &&
                lines.All(index => leader.VerticesCount(index) > 0), "MLeader has invalid branch geometry");
            using (var text = leader.MText)
            {
                Require(text != null && !text.HasFields && !leader.HasFields, "MLeader text with fields cannot be formatted");
                var contents = text.Contents;
                Require(contents != null && contents.Length <= 20000, "MLeader source text exceeds 20000 characters");
                var textColor = leader.TextColor;
                return new LeaderFormatSnapshot
                {
                    landing_enabled = leader.EnableLanding,
                    dogleg_enabled = leader.EnableDogleg,
                    landing_length = leader.DoglegLength,
                    left_attachment = leader.GetTextAttachmentType(LeaderDirectionType.LeftLeader).ToString(),
                    right_attachment = leader.GetTextAttachmentType(LeaderDirectionType.RightLeader).ToString(),
                    text = contents,
                    arrow_points = lines.Select(line => LeaderRepositionNative.Point(leader.GetFirstVertex(line))).ToArray(),
                    dogleg_lengths = clusters.Select(leader.GetDoglegLength).ToArray(),
                    text_style_handle = leader.TextStyleId.IsNull ? "0" : leader.TextStyleId.Handle.ToString(),
                    text_color = $"{textColor.ColorMethod}:{textColor.ColorValue}",
                    text_height = leader.TextHeight,
                    text_width = text.Width,
                    line_spacing_factor = text.LineSpacingFactor
                };
            }
        }

        private static string ResolveAttachment(string currentName, string requested, bool? underline, string side)
        {
            if (requested == null && !underline.HasValue)
                return currentName;
            var current = (TextAttachmentType)Enum.Parse(typeof(TextAttachmentType), currentName);
            var currentPosition = WithoutUnderline(current);
            var position = requested == null ? currentPosition : ParsePosition(requested);
            bool underlined = underline ?? (currentPosition != current);
            if (!underlined)
                return position.ToString();
            if (position == currentPosition && current != currentPosition)
                return currentName;
            if (position == TextAttachmentType.AttachmentBottomOfTop)
                return TextAttachmentType.AttachmentBottomOfTopLine.ToString();
            if (position == TextAttachmentType.AttachmentBottomOfBottom)
                return TextAttachmentType.AttachmentBottomLine.ToString();
            throw new ArgumentException(side + " attachment must be bottom_of_first_line or bottom_of_last_line for native underline");
        }

        private static TextAttachmentType ParsePosition(string position)
        {
            switch (position)
            {
                case "top_of_first_line": return TextAttachmentType.AttachmentTopOfTop;
                case "middle_of_first_line": return TextAttachmentType.AttachmentMiddleOfTop;
                case "middle": return TextAttachmentType.AttachmentMiddle;
                case "middle_of_last_line": return TextAttachmentType.AttachmentMiddleOfBottom;
                case "bottom_of_last_line": return TextAttachmentType.AttachmentBottomOfBottom;
                case "bottom_of_first_line": return TextAttachmentType.AttachmentBottomOfTop;
                default: throw new ArgumentException("unsupported native text attachment: " + position);
            }
        }

        private static TextAttachmentType WithoutUnderline(TextAttachmentType attachment)
        {
            switch (attachment)
            {
                case TextAttachmentType.AttachmentBottomLine: return TextAttachmentType.AttachmentBottomOfBottom;
                case TextAttachmentType.AttachmentBottomOfTopLine:
                case TextAttachmentType.AttachmentAllLine: return TextAttachmentType.AttachmentBottomOfTop;
                case TextAttachmentType.AttachmentLinedCenter: return TextAttachmentType.AttachmentCenter;
                default: return attachment;
            }
        }

        internal sealed class Plan
        {
            private readonly int[] _clusters;

            internal Plan(LeaderFormatSnapshot before, LeaderFormatSnapshot after, int[] clusters)
            {
                Before = before;
                After = after;
                _clusters = clusters;
            }

            internal LeaderFormatSnapshot Before { get; }
            internal LeaderFormatSnapshot After { get; }
            internal bool WouldChange => !Before.Matches(After);

            internal void Apply(MLeader leader)
            {
                if (!WouldChange) return;
                if (After.text != Before.text)
                {
                    using (var text = leader.MText)
                    {
                        text.Contents = After.text;
                        leader.MText = text;
                    }
                }
                SetAttachment(leader, LeaderDirectionType.LeftLeader, Before.left_attachment, After.left_attachment);
                SetAttachment(leader, LeaderDirectionType.RightLeader, Before.right_attachment, After.right_attachment);
                SetLanding(leader, _clusters, After.landing_enabled, After.dogleg_enabled,
                    After.landing_length, After.dogleg_lengths);
                Require(After.Matches(Capture(leader, out _, out _)), "native leader format readback mismatch");
            }

            private static void SetAttachment(MLeader leader, LeaderDirectionType side, string before, string after)
            {
                if (before != after)
                    leader.SetTextAttachmentType((TextAttachmentType)Enum.Parse(typeof(TextAttachmentType), after), side);
            }
        }

        private static void SetLanding(MLeader leader, int[] clusters, bool landing, bool dogleg, double length, double[] lengths)
        {
            if (leader.EnableLanding != landing) leader.EnableLanding = landing;
            if (leader.EnableDogleg != dogleg) leader.EnableDogleg = dogleg;
            if (leader.DoglegLength != length) leader.DoglegLength = length;
            for (int i = 0; i < clusters.Length; i++)
                if (leader.GetDoglegLength(clusters[i]) != lengths[i])
                    leader.SetDoglegLength(clusters[i], lengths[i]);
        }

        private static void VerifyLanding(MLeader leader, int[] clusters, bool landing, bool dogleg, double length, double[] lengths)
        {
            Require(leader.EnableLanding == landing && leader.EnableDogleg == dogleg && leader.DoglegLength == length &&
                clusters.Select(leader.GetDoglegLength).SequenceEqual(lengths), "native leader landing readback mismatch");
        }

        internal static void Require(bool condition, string message)
        {
            if (!condition) throw new ArgumentException(message);
        }
    }
}
