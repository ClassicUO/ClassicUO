// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Collections.Generic;
using System.Text;

namespace ClassicUO.Game.UI.Gumps
{
    // Text contains explicit breaks only. A row is a range into that same text for
    // drawing, hit testing, copying and sending. All offsets are UTF-16 offsets.
    internal sealed class BookDocument
    {
        internal const int Width = 156;
        internal const int MaxLineLength = 79;
        internal readonly record struct Row(int Start, int Length)
        {
            public int End => Start + Length;
        }

        private readonly record struct State(string Text, int Anchor, int Cursor, int BlankRows, bool AtEnd);
        private readonly List<State> _undo = new(), _redo = new();
        private readonly Func<char, int> _width;
        private readonly int _capacity;
        private List<Row> _rows = new();
        private List<Row> _scratch = new();
        private int _blankRows;
        private bool _atEnd;

        public BookDocument(int capacity, Func<char, int> width)
        {
            _capacity = capacity;
            _width = width;
            _rows.Add(new Row(0, 0));
        }

        public string Text { get; private set; } = "";
        public int Anchor { get; private set; }
        public int Cursor { get; private set; }
        public int Start => Math.Min(Anchor, Cursor);
        public int End => Math.Max(Anchor, Cursor);
        public IReadOnlyList<Row> Rows => _rows;
        public int CurrentRow => RowAt(Cursor) + _blankRows - (_atEnd ? 1 : 0);

        public int RowAt(int offset)
        {
            int lo = 0, hi = _rows.Count;
            while (lo + 1 < hi)
            {
                int mid = (lo + hi) / 2;
                if (_rows[mid].Start <= offset)
                {
                    lo = mid;
                }
                else
                {
                    hi = mid;
                }
            }
            return lo;
        }

        public void Move(int offset, bool extend, int blankRows = 0)
        {
            _atEnd = false;
            Cursor = Math.Clamp(offset, 0, Text.Length);
            if (!extend)
            {
                Anchor = Cursor;
            }
            _blankRows = extend ? 0 : blankRows;
        }

        public void Place(int row, int x, bool extend)
        {
            row = Math.Clamp(row, 0, _capacity - 1);
            if (row >= _rows.Count)
            {
                Move(Text.Length, extend, row - _rows.Count + 1);
                return;
            }

            Row range = _rows[row];
            int i = range.Start;
            while (i < range.End)
            {
                int w = _width(Text[i]);
                if (x * 2 < w)
                {
                    break;
                }
                x -= w;
                i++;
            }
            Move(i, extend);
            // A soft break shares its last insertion point with the next row.
            if (i == range.End && row + 1 < _rows.Count && _rows[row + 1].Start == i)
            {
                _atEnd = true;
            }
        }

        public int X(int row, int offset)
        {
            int x = 0;
            if (row < _rows.Count)
            {
                for (int i = _rows[row].Start; i < Math.Min(offset, _rows[row].End); i++)
                {
                    x += _width(Text[i]);
                }
            }
            return x;
        }

        private State Snapshot => new(Text, Anchor, Cursor, _blankRows, _atEnd);

        public bool Load(string text)
        {
            if (!Layout(text))
            {
                return false;
            }
            _undo.Clear();
            _redo.Clear();
            Move(Cursor, false);
            return true;
        }

        public bool Replace(string value, int delete = 0)
        {
            int start = Start, end = End;
            if (start == end && delete != 0)
            {
                if (_blankRows > 0)
                {
                    if (delete < 0)
                    {
                        _blankRows--;
                    }
                    return true;
                }
                start = Math.Max(0, start + Math.Min(delete, 0));
                end = Math.Min(Text.Length, end + Math.Max(delete, 0));
            }

            if (value.Length > _capacity * (MaxLineLength + 1))
            {
                return false;
            }
            value = value.ReplaceLineEndings("\n").Replace("\t", "   ");
            if (_blankRows > 0 && value.Length > 0)
            {
                value = new string('\n', _blankRows) + value;
            }

            var before = Snapshot;
            string next = string.Concat(Text.AsSpan(0, start), value, Text.AsSpan(end));
            if (!Layout(next))
            {
                return false;
            }
            if (before.Text != next)
            {
                if (_undo.Count == 64)
                {
                    _undo.RemoveAt(0);
                }
                _undo.Add(before);
                _redo.Clear();
            }
            Move(start + value.Length, false);
            return true;
        }

        public void Undo(bool redo)
        {
            var source = redo ? _redo : _undo;
            if (source.Count == 0)
            {
                return;
            }
            (redo ? _undo : _redo).Add(Snapshot);
            State state = source[^1];
            source.RemoveAt(source.Count - 1);
            Layout(state.Text);
            Anchor = state.Anchor;
            Cursor = state.Cursor;
            _blankRows = state.BlankRows;
            _atEnd = state.AtEnd;
        }

        private bool Layout(string text)
        {
            _scratch.Clear();
            int start = 0, width = 0, space = -1;
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                if (c == '\n')
                {
                    _scratch.Add(new Row(start, i - start));
                    start = i + 1;
                    space = -1;
                    width = 0;
                }
                else
                {
                    if (char.IsControl(c) || char.IsSurrogate(c))
                    {
                        return false;
                    }
                    int glyph = _width(c);
                    if (glyph <= 0 || glyph > Width)
                    {
                        return false;
                    }
                    // Keep trailing spaces on the original row even past the margin.
                    // The next word still wraps and the wire length limit still applies.
                    if ((c != ' ' && width + glyph > Width) || i - start == MaxLineLength)
                    {
                        int next = space >= start ? space + 1 : i;
                        _scratch.Add(new Row(start, next - start));
                        start = next;
                        i = next - 1;
                        width = 0;
                        space = -1;
                    }
                    else
                    {
                        width += glyph;
                        if (c == ' ')
                        {
                            space = i;
                        }
                    }
                }
                if (_scratch.Count >= _capacity)
                {
                    return false;
                }
            }
            _scratch.Add(new Row(start, text.Length - start));
            (_rows, _scratch) = (_scratch, _rows);
            Text = text;
            return true;
        }
    }
}
