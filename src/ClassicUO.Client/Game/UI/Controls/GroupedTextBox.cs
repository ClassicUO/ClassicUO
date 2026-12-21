// SPDX-License-Identifier: BSD-2-Clause

using ClassicUO.Assets;
using ClassicUO.Game.UI.Gumps;
using System;
using System.Collections.Generic;
using System.Text;

namespace ClassicUO.Game.UI.Controls
{
    // Optional suffix on the last textentrylimited: "group <count>".
    // Older clients still see ordinary fields. The reply always uses their original
    // IDs and lengths so no server needs to relax its per-entry packet limit.
    internal sealed class GroupedTextBox : StbTextBox
    {
        private readonly int _count;
        private readonly int _size;
        private readonly Gump _gump;

        private GroupedTextBox(Gump gump, StbTextBox first, int height, int size, int count, string text)
            : base(1, size * count, first.Width, true, FontStyle.BlackBorder, first.Hue)
        {
            _gump = gump;
            _size = size;
            _count = count;
            X = first.X;
            Y = first.Y;
            Width = first.Width;
            Height = height;
            LocalSerial = first.LocalSerial;
            IsFromServer = _fromServer = true;
            Multiline = true;
            SetText(text);
        }

        public static void TryGroup(Gump gump, int page, List<string> parts)
        {
            if (parts.Count != 11 || parts[9] != "group" ||
                !int.TryParse(parts[10], out int count) || count is < 2 or > 16 ||
                !int.TryParse(parts[8], out int size) || size is < 1 or > 239 ||
                gump.Children.Count < count)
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
                if (gump.Children[index + i] is not StbTextBox box || box is GroupedTextBox ||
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

            var editor = new GroupedTextBox(gump, first, height, size, count, text.ToString());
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

        protected override void OnTextInput(string value)
        {
            if (string.IsNullOrEmpty(value))
            {
                return;
            }
            // Standard gump replies carry printable text. Wrap visually without
            // introducing breaks or dropping words when pasting paragraphs.
            value = value.ReplaceLineEndings(" ").Replace("\t", "   ");
            if (value.Length > EntryLimit - Length + Math.Abs(SelectionEnd - SelectionStart))
            {
                GameActions.Print(_gump.World, $"Edit cancelled. This field allows {EntryLimit} characters.");
                return;
            }
            foreach (char c in value)
            {
                if (char.IsControl(c) || char.IsSurrogate(c) || _rendererText.GetCharWidth(c) <= 0)
                {
                    GameActions.Print(_gump.World, "Edit cancelled. Unsupported character.");
                    return;
                }
            }
            base.OnTextInput(value);
        }

        public void AppendEntries(List<Tuple<ushort, string>> entries) =>
            Split(entries, (ushort)LocalSerial, _size, _count, Text);

        internal static void Split(List<Tuple<ushort, string>> entries, ushort first, int size, int count, string value)
        {
            for (int i = 0; i < count; i++)
            {
                int start = i * size;
                string part = start >= value.Length ? "" : value.Substring(start, Math.Min(size, value.Length - start));
                entries.Add(Tuple.Create((ushort)(first + i), part));
            }
        }
    }
}
