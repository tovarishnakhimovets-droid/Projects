using System;
using Autodesk.AutoCAD.Colors;
using Autodesk.AutoCAD.DatabaseServices;

namespace Bimwright.Dwg.Plugin.Annotation
{
    internal static class LeaderTextFormatNative
    {
        internal static void Apply(MLeader leader, LeaderTextFormatOptions options, Database db, Transaction tx,
            bool removeUnderline)
            => Prepare(leader, options, db, tx, removeUnderline: removeUnderline)?.Invoke(leader);

        internal static Action<MLeader> Prepare(MLeader leader, LeaderTextFormatOptions options, Database db,
            Transaction tx, string baseline = null, bool removeUnderline = false)
        {
            if (options == null) return null;
            Require(leader.ContentType == ContentType.MTextContent && !leader.HasFields,
                "text_format requires native MLeader with MText and no fields");
            using (var text = leader.MText)
            {
                Require(text != null && !text.HasFields && !text.Contents.Contains("%<"),
                    "text_format requires native MText without fields");
                var styleId = leader.TextStyleId;
                if (options.text_style != null)
                {
                    if (!AnnotationEntityFactory.TryResolveTextStyle(options.text_style, db, tx, out styleId, out var error))
                        throw new ArgumentException(error);
                    text.TextStyleId = styleId;
                }

                var contents = options.contents ?? baseline;
                if (contents != null && contents != text.Contents) text.Contents = contents;
                var color = GetColor(options);
                bool wholeText = options.find_text == null;
                bool changeHeight = wholeText && options.height.HasValue;
                if (wholeText && color != null) text.Color = color;
                if (changeHeight) text.TextHeight = options.height.Value;
                if (options.width.HasValue) text.Width = options.width.Value;
                if (options.line_spacing_factor.HasValue) text.LineSpacingFactor = options.line_spacing_factor.Value;
                EditCharacters(text, options, color);
                if (options.script == "superscript" || options.script == "subscript")
                    ApplyScript(text, options);
                if (removeUnderline)
                {
                    var unadorned = LeaderFormatOptions.StripUnderline(text.Contents);
                    if (unadorned != text.Contents) text.Contents = unadorned;
                }

                // Keep only managed values between read-only preflight and write.
                var finalContents = text.Contents;
                var width = text.Width;
                var spacing = text.LineSpacingFactor;
                var height = changeHeight ? options.height.Value : leader.TextHeight;
                var textColor = wholeText && color != null ? color : leader.TextColor;
                var colorKey = ColorKey(textColor);
                var expectedStyle = text.TextStyleId;
                return target =>
                {
                    using (var edited = target.MText)
                    {
                        if (options.text_style != null) edited.TextStyleId = styleId;
                        if (wholeText && color != null) edited.Color = color;
                        if (changeHeight) edited.TextHeight = height;
                        if (options.width.HasValue) edited.Width = width;
                        if (options.line_spacing_factor.HasValue) edited.LineSpacingFactor = spacing;
                        if (edited.Contents != finalContents) edited.Contents = finalContents;
                        target.MText = edited;
                    }
                    if (options.text_style != null && target.TextStyleId != styleId) target.TextStyleId = styleId;
                    if (wholeText && color != null && ColorKey(target.TextColor) != colorKey) target.TextColor = color;
                    if (changeHeight && !Near(target.TextHeight, height)) target.TextHeight = height;
                    using (var after = target.MText)
                    {
                        Require(after != null && after.Contents == finalContents &&
                            after.TextStyleId == expectedStyle && target.TextStyleId == styleId &&
                            ColorKey(target.TextColor) == colorKey && Near(target.TextHeight, height) &&
                            Near(after.Width, width) && Near(after.LineSpacingFactor, spacing),
                            "native text_format readback differs from the prepared MText");
                    }
                };
            }
        }

        private static void EditCharacters(MText text, LeaderTextFormatOptions options, Color color)
        {
            bool changeFragmentHeight = options.find_text != null && options.height.HasValue;
            if (options.font == null && !options.bold.HasValue && !options.italic.HasValue &&
                !options.underline.HasValue && !options.overline.HasValue && !options.strikethrough.HasValue &&
                !options.width_factor.HasValue && !options.tracking_factor.HasValue && !options.oblique_degrees.HasValue &&
                options.letter_case == null && options.stack == null && options.script != "normal" &&
                options.alignment == null && options.clear_formatting == null && color == null && !changeFragmentHeight)
                return;

            using (var editor = TextEditor.CreateTextEditor(text))
            {
                Require(editor != null, "AutoCAD could not create the MText editor");
                Select(editor, text.Text, options.find_text);
                var selection = editor.Selection;
                Require(selection != null, "no text matched text_format");
                switch (options.clear_formatting)
                {
                    case "all": selection.RemoveAllFormatting(); break;
                    case "character": selection.RemoveCharacterFormatting(); break;
                    case "paragraph": selection.RemoveParagraphFormatting(); break;
                }
                if (options.font != null)
                    selection.Font = FindFont(editor, selection, options.font);
                if (options.bold.HasValue)
                {
                    Require(!options.bold.Value || selection.Font is { IsTrueType: true }, "bold requires a TrueType font");
                    selection.Bold = options.bold.Value;
                }
                if (options.italic.HasValue)
                {
                    Require(!options.italic.Value || selection.Font is { IsTrueType: true }, "italic requires a TrueType font");
                    selection.Italic = options.italic.Value;
                }
                if (options.underline.HasValue) selection.Underline = options.underline.Value;
                if (options.overline.HasValue) selection.Overline = options.overline.Value;
                if (options.strikethrough.HasValue) selection.Strikethrough = options.strikethrough.Value;
                if (color != null) selection.Color = color;
                if (changeFragmentHeight) selection.Height = options.height.Value;
                if (options.width_factor.HasValue) selection.WidthScale = options.width_factor.Value;
                if (options.tracking_factor.HasValue) selection.TrackingFactor = options.tracking_factor.Value;
                if (options.oblique_degrees.HasValue) selection.ObliqueAngle = options.oblique_degrees.Value * Math.PI / 180d;
                if (options.alignment != null)
                    foreach (var paragraph in selection.Paragraphs)
                        paragraph.Alignment = Alignment(options.alignment);
                if (options.letter_case == "upper") selection.ChangeToUppercase();
                if (options.letter_case == "lower") selection.ChangeToLowercase();
                if (options.stack == "stack")
                {
                    Require(selection.CanStack, "selection cannot be stacked; use text containing /, # or ^");
                    selection.Stack();
                }
                if (options.stack == "unstack" || options.script == "normal")
                {
                    if (selection.CanUnStack) selection.UnStack();
                    else Require(options.stack != "unstack", "selection contains no stack to unpack");
                }
                editor.Close(TextEditor.ExitStatus.ExitSave);
            }
        }

        private static void Select(TextEditor editor, string visibleText, string find)
        {
            if (find == null)
            {
                editor.SelectAll();
                return;
            }
            int first = visibleText.IndexOf(find, StringComparison.Ordinal);
            Require(first >= 0 && visibleText.IndexOf(find, first + 1, StringComparison.Ordinal) < 0,
                "find_text must match exactly one visible text fragment");
            var start = editor.StartOfText;
            var end = editor.EndOfText;
            editor.FindTextW(find, TextEditor.TextFindFlags.MatchCase, ref start, ref end);
            editor.MakeSelection(start, end);
            Require(editor.Selection?.SelectionString == find, "AutoCAD did not select the exact requested fragment");
        }

        private static Font FindFont(TextEditor editor, TextEditorSelection selection, string name)
        {
            for (int i = 0; i < editor.FontCount; i++)
            {
                var font = editor.GetFont(i);
                if (string.Equals(font.Name, name, StringComparison.OrdinalIgnoreCase) && selection.CanSupportFont(font))
                    return font;
            }
            throw new ArgumentException("font is unavailable to the native MText editor: " + name);
        }

        private static void ApplyScript(MText text, LeaderTextFormatOptions options)
        {
            var find = options.find_text ?? text.Text;
            if (options.letter_case == "upper") find = find.ToUpperInvariant();
            if (options.letter_case == "lower") find = find.ToLowerInvariant();
            Require(!string.IsNullOrWhiteSpace(find) && find.IndexOfAny(new[] { '\r', '\n', '\\', '{', '}', ';', '^', '/', '#', '%' }) < 0,
                "superscript or subscript requires one plain single-line fragment");
            int first = text.Text.IndexOf(find, StringComparison.Ordinal);
            Require(first >= 0 && text.Text.IndexOf(find, first + 1, StringComparison.Ordinal) < 0,
                "superscript or subscript requires a unique visible fragment");
            var raw = text.Contents;
            int start = FindLiteralRun(raw, find);
            Require(start >= 0, "superscript or subscript must target one contiguous native text run");
            var stack = options.script == "superscript" ? find + "^ " : " ^" + find;
            text.Contents = raw.Substring(0, start) + @"\S" + stack + ";" + raw.Substring(start + find.Length);
        }

        private static int FindLiteralRun(string contents, string find)
        {
            int match = -1;
            for (int i = 0; i < contents.Length; i++)
            {
                if (contents[i] == '\\' && i + 1 < contents.Length)
                {
                    char code = contents[++i];
                    if ("AaCcFfHhPpQqSsTtWw".IndexOf(code) >= 0 && code != 'P')
                    {
                        i = contents.IndexOf(';', i + 1);
                        if (i < 0) return -1;
                    }
                    else if (code == 'U') i += 5;
                    continue;
                }
                if (i + find.Length > contents.Length ||
                    string.CompareOrdinal(contents, i, find, 0, find.Length) != 0) continue;
                if (match >= 0) return -1;
                match = i;
            }
            return match;
        }

        private static Color GetColor(LeaderTextFormatOptions options)
        {
            if (options.color_rgb != null)
                return Color.FromRgb((byte)options.color_rgb[0], (byte)options.color_rgb[1], (byte)options.color_rgb[2]);
            if (!options.color_index.HasValue) return null;
            short index = (short)options.color_index.Value;
            return Color.FromColorIndex(index == 256 ? ColorMethod.ByLayer : index == 0 ? ColorMethod.ByBlock : ColorMethod.ByAci, index);
        }

        private static TextEditorParagraph.AlignmentType Alignment(string value)
        {
            switch (value)
            {
                case "left": return TextEditorParagraph.AlignmentType.AlignmentLeft;
                case "center": return TextEditorParagraph.AlignmentType.AlignmentCenter;
                case "right": return TextEditorParagraph.AlignmentType.AlignmentRight;
                case "justify": return TextEditorParagraph.AlignmentType.AlignmentJustify;
                case "distributed": return TextEditorParagraph.AlignmentType.AlignmentDistribute;
                default: throw new ArgumentException("unsupported text paragraph alignment");
            }
        }

        internal static string ColorKey(Color color) => color.ColorMethod + ":" + color.ColorValue;
        private static bool Near(double a, double b) => Math.Abs(a - b) <= 1e-10 * Math.Max(1d, Math.Abs(a));
        private static void Require(bool condition, string message)
        {
            if (!condition) throw new ArgumentException(message);
        }
    }
}
