// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Text;

namespace ClassicUO.Game.UI.Gumps
{
    internal sealed class BookPages
    {
        internal const int MaxRows = 19;
        private readonly Func<char, int> _width;
        private readonly string[][] _received;
        private readonly string[][] _sent;
        private int _loaded;
        private bool _changed;
        private bool _edited;
        private bool _refreshing;

        public BookPages(int count, Func<char, int> width)
        {
            _width = width;
            _received = new string[count][];
            _sent = new string[count][];
        }

        public int Count => _received.Length;
        public int Lines { get; private set; } = 8;
        public BookDocument Document { get; private set; }
        public bool Conflict { get; private set; }
        public bool Dirty { get; private set; }
        public bool Known(int page) => _received[page] != null;
        public string[] Original(int page) => _received[page];

        public void BeginRefresh() => _refreshing = true;

        public void Receive(int page, string[] rows)
        {
            if (Equal(_received[page], rows) && (!_refreshing || _sent[page] == null))
            {
                return;
            }
            if (_edited)
            {
                if (!Equal(_sent[page], rows))
                {
                    Conflict = true;
                }
                return;
            }
            if (!Known(page))
            {
                _loaded++;
            }
            _received[page] = rows;
            _changed = true;
        }

        private static bool Equal(string[] a, string[] b)
        {
            if (a == null || b == null)
            {
                return false;
            }
            for (int i = 0; i < Math.Max(a.Length, b.Length); i++)
            {
                if ((i < a.Length ? a[i] : "") != (i < b.Length ? b[i] : ""))
                {
                    return false;
                }
            }
            return true;
        }

        public void Refresh()
        {
            // A partial book can be read, but never treat missing pages as empty edits.
            if (!_changed || _loaded != Count)
            {
                return;
            }
            _changed = false;
            Lines = 8;
            foreach (var page in _received)
            {
                if (page.Length > 10)
                {
                    Document = null;
                    return;
                }
                if (page.Length > 8)
                {
                    Lines = 10;
                }
            }

            var text = new StringBuilder();
            int previous = 0;
            for (int p = 0; p < Count; p++)
            {
                string[] rows = _received[p];
                for (int i = 0; i < rows.Length; i++)
                {
                    if (rows[i].Length == 0)
                    {
                        continue;
                    }
                    int index = p * Lines + i;
                    text.Append('\n', index - previous);
                    text.Append(rows[i]);
                    previous = index;
                }
            }

            var doc = new BookDocument(Count * Lines, _width);
            if (!doc.Load(text.ToString()))
            {
                Document = null;
                return;
            }
            // A wider server font or an embedded break must never silently repaginate a book.
            for (int p = 0; p < Count; p++)
            {
                if (!Equal(_received[p], Page(doc, p)))
                {
                    Document = null;
                    return;
                }
            }
            if (Document != null)
            {
                doc.Move(Document.Anchor, false);
                doc.Move(Document.Cursor, true);
            }
            Document = doc;
        }

        private string[] Page(BookDocument doc, int page)
        {
            var rows = new string[Lines];
            for (int i = 0; i < Lines; i++)
            {
                int index = page * Lines + i;
                if (index < doc.Rows.Count)
                {
                    var row = doc.Rows[index];
                    rows[i] = doc.Text.Substring(row.Start, row.Length);
                }
                else
                {
                    rows[i] = "";
                }
            }
            if (Lines == 10 && rows[9] == "" && rows[8] == "")
            {
                Array.Resize(ref rows, 8);
            }
            return rows;
        }

        public void MarkEdited()
        {
            _edited = Dirty = true;
        }

        public void Flush(Func<int, string[], bool> send)
        {
            if (!Dirty || Conflict || Document == null)
            {
                return;
            }
            for (int p = 0; p < Count; p++)
            {
                var rows = Page(Document, p);
                if (!Equal(rows, _sent[p] ?? _received[p]))
                {
                    if (!send(p + 1, rows))
                    {
                        return;
                    }
                    _sent[p] = rows;
                }
            }
            Dirty = false;
        }
    }
}
