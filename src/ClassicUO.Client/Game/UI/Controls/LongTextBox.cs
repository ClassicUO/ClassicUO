// SPDX-License-Identifier: BSD-2-Clause

using ClassicUO.Assets;
using ClassicUO.Game.UI.Gumps;
using System;
using System.Collections.Generic;
using System.Text;

namespace ClassicUO.Game.UI.Controls
{
    // A server can append "longtext <limit> [fallback count]" to textentrylimited.
    // Use "longtextlines" only when the server accepts LF in this field.
    // Reply once under the marked control's ID, even when several fallback controls
    // were supplied for older clients. Ordinary entries keep their legacy limit.
    internal sealed class LongTextBox : StbTextBox
    {
        private readonly Gump _gump;

        private LongTextBox(Gump gump, StbTextBox first, int height, int limit, uint id, string text)
            : base(1, limit, first.Width, true, FontStyle.BlackBorder, first.Hue)
        {
            _gump = gump;
            X = first.X;
            Y = first.Y;
            Width = first.Width;
            Height = height;
            LocalSerial = id;
            IsFromServer = _fromServer = true;
            Multiline = true;
            SetText(text);
        }

        internal static bool TryGetLimits(List<string> parts, out int limit, out int count)
        {
            limit = 0;
            count = 1;
            return parts.Count is 11 or 12 && (parts[9] is "longtext" or "longtextlines") &&
                int.TryParse(parts[10], out limit) && limit is >= 240 and <= 4096 &&
                (parts.Count == 11 || int.TryParse(parts[11], out count) && count is >= 1 and <= 16);
        }

        public static void TryEnable(Gump gump, int page, List<string> parts)
        {
            if (!TryGetLimits(parts, out int limit, out int count) || gump.Children.Count < count ||
                !int.TryParse(parts[8], out int size) || size < 1 || size > (count == 1 ? limit : 239))
            {
                return;
            }

            int index = gump.Children.Count - count;
            if (gump.Children[index] is not StbTextBox first || first.Width is < 64 or > 2048 ||
                first.LocalSerial + (long)count > 65536)
            {
                return;
            }
            var text = new StringBuilder();
            bool focused = false;
            int height = 0;
            for (int i = 0; i < count; i++)
            {
                if (gump.Children[index + i] is not StbTextBox box || box is LongTextBox ||
                    box.Page != page || box.LocalSerial != first.LocalSerial + i ||
                    box.EntryLimit != size || box.X != first.X || box.Width != first.Width ||
                    box.Y < (long)first.Y + height || box.Height < 1 ||
                    (long)box.Y + box.Height - first.Y > 2048)
                {
                    return;
                }
                height = box.Y + box.Height - first.Y;
                text.Append(box.Text);
                focused |= box.HasKeyboardFocus;
            }

            if (text.Length > limit)
            {
                return;
            }
            var editor = new LongTextBox(gump, first, height, limit, gump.Children[^1].LocalSerial, text.ToString())
            {
                PreserveLineBreaks = parts[9] == "longtextlines"
            };
            for (int i = 0; i < count; i++)
            {
                var child = gump.Children[index];
                gump.Remove(child);
                child.Dispose();
            }
            gump.Add(editor, page);
            if (focused)
            {
                editor.SetKeyboardFocus();
            }
        }

        internal static string NormalizeInput(string value, bool preserveLineBreaks) =>
            value.ReplaceLineEndings(preserveLineBreaks ? "\n" : " ").Replace("\t", "   ");

        protected override void OnTextInput(string value)
        {
            if (string.IsNullOrEmpty(value))
            {
                return;
            }
            value = NormalizeInput(value, PreserveLineBreaks);
            if (value.Length > EntryLimit - Length + Math.Abs(SelectionEnd - SelectionStart))
            {
                GameActions.Print(_gump.World, $"Edit cancelled. This field allows {EntryLimit} characters.");
                return;
            }
            foreach (char c in value)
            {
                if (PreserveLineBreaks && c == '\n')
                {
                    continue;
                }
                if (char.IsControl(c) || char.IsSurrogate(c) || _rendererText.GetCharWidth(c) <= 0)
                {
                    GameActions.Print(_gump.World, "Edit cancelled. Unsupported character.");
                    return;
                }
            }
            base.OnTextInput(value);
        }
    }
}
