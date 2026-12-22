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
        private bool _changed;
        private bool _edited;
        private bool _refreshing;

        public BookPages(int count, Func<char, int> width)
        {
            _width = width;
            _received = new string[count][];
            _sent = new string[count][];
            // A writable book can arrive as just a header, with no page packets at all.
            Document = new BookDocument(count * Lines, width);
        }

        public int Count => _received.Length;
        public int Lines { get; private set; } = 8;
        public BookDocument Document { get; private set; }
        public bool Conflict { get; private set; }
        public bool Dirty { get; private set; }
        public bool Known(int page) => _received[page] != null;
        // UOX3 treats 0x66 requests for writable books as page writes.
        public bool NeedsRequest(int page, bool editable) =>
            !editable && (uint)page < Count && !Known(page);

        public string[] Original(int page) => _received[page] ?? Array.Empty<string>();

        public void BeginRefresh() => _refreshing = true;

        public void Receive(int page, string[] rows)
        {
            if (Equal(_received[page], rows) && (!_refreshing || _sent[page] == null))
            {
                return;
            }
            if (_edited)
            {
                // A late blank response confirms the implicit blank baseline.
                if (!Known(page) && (!_refreshing || _sent[page] == null) && Equal(Original(page), rows))
                {
                    _received[page] = rows;
                    return;
                }
                if (!Equal(_sent[page], rows))
                {
                    Conflict = true;
                }
                return;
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
            if (!_changed)
            {
                return;
            }
            _changed = false;
            Lines = 8;
            foreach (var page in _received)
            {
                if (page == null)
                {
                    continue;
                }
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
                string[] rows = Original(p);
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
                if (Known(p) && !Equal(_received[p], Page(doc, p)))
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
                // An omitted page starts blank. Once sent, compare against the last
                // successful write so that clearing it is also a real change.
                if (!Known(p) && _sent[p] == null && p * Lines >= Document.Rows.Count)
                {
                    continue;
                }
                var rows = Page(Document, p);
                if (!Equal(rows, _sent[p] ?? Original(p)))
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
