// SPDX-License-Identifier: BSD-2-Clause

using ClassicUO.Game.UI.Gumps;
using ClassicUO.IO;
using ClassicUO.Network;
using System.Collections.Generic;
using Xunit;

namespace ClassicUO.UnitTests.Game
{
    public class BookEditingTests
    {
        private static BookPages Blank(int pages)
        {
            var book = new BookPages(pages, _ => 6);
            for (int p = 0; p < pages; p++)
            {
                book.Receive(p, []);
            }
            book.Refresh();
            return book;
        }

        [Fact]
        public void PasteWrapsWithoutChangingClipboardText()
        {
            var doc = Blank(2).Document;
            string text = "one two three four five six seven eight";
            Assert.True(doc.Replace(text + "\r\n\r\nlast\rline\tend"));
            Assert.Equal(text + "\n\nlast\nline   end", doc.Text);
            Assert.Equal(24, doc.Rows[0].End);
            doc.Place(0, 156, false);
            Assert.Equal(0, doc.CurrentRow);
            Assert.Equal(doc.Rows[0].End, doc.Cursor);
            doc.Move(doc.Cursor, false);
            Assert.Equal(1, doc.CurrentRow);
        }

        [Fact]
        public void ReplacementAndUndoAreAtomic()
        {
            var doc = new BookDocument(2, _ => 6);
            Assert.True(doc.Replace("first\nlast"));
            doc.Move(1, false);
            doc.Move(4, true);
            Assert.False(doc.Replace("x\ny"));
            Assert.False(doc.Replace("😀"));
            Assert.Equal(("first\nlast", 1, 4), (doc.Text, doc.Anchor, doc.Cursor));
            Assert.True(doc.Replace("oo"));
            Assert.Equal("foot\nlast", doc.Text);
            doc.Undo(false);
            Assert.Equal(("first\nlast", 1, 4), (doc.Text, doc.Anchor, doc.Cursor));
            doc.Undo(true);
            Assert.Equal("foot\nlast", doc.Text);
        }

        [Fact]
        public void DirtyPagesAreIsolatedAndCleared()
        {
            var book = Blank(2);
            var doc = book.Document;
            Assert.True(doc.Replace("1\n2\n3\n4\n5\n6\n7\n8\n9\n10\n11"));
            book.MarkEdited();
            var sent = new Dictionary<int, string[]>();
            book.Flush(sent.TryAdd);
            Assert.Equal(8, sent[1].Length);
            Assert.Equal("9", sent[2][0]);
            Assert.Equal("11", sent[2][2]);
            book.Receive(0, sent[1]);
            book.Refresh();
            Assert.Same(doc, book.Document);
            doc.Move(0, true);
            Assert.True(doc.Replace("A"));
            Assert.Equal("A", doc.Text);
            book.MarkEdited();
            sent.Clear();
            book.Flush(sent.TryAdd);
            Assert.All(sent[2], row => Assert.Empty(row));
            var other = Blank(2);
            Assert.True(other.Document.Replace("B"));
            Assert.Equal("B", other.Document.Text);
            Assert.Equal("A", doc.Text);
        }

        [Fact]
        public void PartialRefreshNeverWritesUnknownPagesOrOverwritesLocalWork()
        {
            var book = new BookPages(2, _ => 6);
            book.Receive(1, ["last"]);
            book.Refresh();
            Assert.Equal(new string('\n', 8) + "last", book.Document.Text);
            book.Receive(0, []);
            book.Refresh();
            Assert.Equal(8, book.Document.RowAt(book.Document.Text.Length));
            book.Document.Replace("first");
            book.MarkEdited();
            book.Receive(0, ["remote"]);
            book.Refresh();
            Assert.True(book.Conflict);
            Assert.StartsWith("first", book.Document.Text);
            book.Flush((_, _) => throw new System.Exception("Must not overwrite a conflicting page"));
        }

        [Fact]
        public void BlankPageHitAndCapacityUseVisualRows()
        {
            var doc = Blank(3).Document;
            doc.Place(23, 50, false);
            Assert.Equal(23, doc.CurrentRow);
            Assert.Empty(doc.Text);
            Assert.True(doc.Replace(new string('x', 26)));
            Assert.False(doc.Replace("X"));
            Assert.Equal(23, doc.CurrentRow);
            doc.Undo(false);
            Assert.Empty(doc.Text);
            Assert.Equal(23, doc.CurrentRow);
        }

        [Fact]
        public void ExplicitBlankTenRowPageStillIdentifiesExtendedLayout()
        {
            var book = new BookPages(64, _ => 6);
            book.Receive(4, ["", "", "", "", "", "", "", "", "", ""]);
            book.Refresh();
            Assert.Equal(10, book.Lines);
            book.Document.Place(9, 0, false);
            Assert.True(book.Document.Replace("bottom"));
            book.MarkEdited();
            var sent = new Dictionary<int, string[]>();
            book.Flush(sent.TryAdd);
            Assert.Equal("bottom", Assert.Single(sent).Value[9]);
        }

        [Fact]
        public void ExistingExtendedPagesAreNeverTruncated()
        {
            var book = new BookPages(1, _ => 6);
            book.Receive(0, ["1", "", "", "", "", "", "", "", "9", "10"]);
            book.Refresh();
            Assert.Equal(10, book.Lines);
            Assert.EndsWith("10", book.Document.Text);
            book.Receive(0, ["1", "", "", "", "", "", "", "", "9", "10", "11"]);
            book.Refresh();
            Assert.Null(book.Document);
            Assert.Equal("11", book.Original(0)[10]);
        }

        [Fact]
        public void QueueFailureRetainsOnlyUnsentChanges()
        {
            var book = Blank(2);
            book.Document.Replace("one\n2\n3\n4\n5\n6\n7\n8\nnine");
            book.MarkEdited();
            book.Flush((page, _) => page == 1);
            Assert.True(book.Dirty);
            var retry = new Dictionary<int, string[]>();
            book.Flush(retry.TryAdd);
            Assert.False(book.Dirty);
            Assert.Single(retry);
            Assert.Equal("nine", retry[2][0]);
        }

        [Fact]
        public void PagePayloadRoundTripsThreeByteCharactersAndEmptyRows()
        {
            var writer = new StackDataWriter(16);
            try
            {
                string[] lines = [new string('界', 11), "", new string('é', 79)];
                NetClientExt.WriteBookPage(ref writer, 2, lines);
                var reader = new StackDataReader(writer.BufferWritten);
                var result = PacketHandlers.ReadBookPages(ref reader, reader.ReadUInt16BE(), 2, true);
                Assert.Equal(1, Assert.Single(result).Index);
                Assert.Equal(lines, result[0].Rows);
            }
            finally
            {
                writer.Dispose();
            }
        }

        [Fact]
        public void MalformedBatchCannotSpillIntoAnAdjacentPage()
        {
            byte[] data = [0, 1, 0, 1, 65, 0, 0, 2, 0, 1, 66];
            var reader = new StackDataReader(data);
            Assert.Null(PacketHandlers.ReadBookPages(ref reader, 2, 2, true));
            data[1] = 0;
            reader = new StackDataReader(data);
            Assert.Null(PacketHandlers.ReadBookPages(ref reader, 1, 2, true));
        }

        [Fact]
        public void TypingAndPasteProduceTheSamePagesAndSelection()
        {
            const string text = "One two three four five six seven eight nine.\n2\n3\n4\n5\n6\n7\n8\n9";
            var typed = Blank(3).Document;
            var pasted = Blank(3).Document;
            foreach (char c in text)
            {
                Assert.True(typed.Replace(c.ToString()));
            }
            Assert.True(pasted.Replace(text));
            Assert.Equal(typed.Rows, pasted.Rows);
            Assert.Equal(typed.CurrentRow, pasted.CurrentRow);
            typed.Move(4, true);
            Assert.Equal(text[4..], typed.Text[typed.Start..typed.End]);
            Assert.True(typed.Replace(""));
            Assert.Equal("One ", typed.Text);
            typed.Undo(false);
            Assert.Equal(text, typed.Text);
        }

        [Fact]
        public void WritableBooksNeverRequestPagesOnOpenOrNavigation()
        {
            var book = new BookPages(64, _ => 6);
            book.Receive(1, ["saved"]);
            book.Refresh();
            for (int page = -1; page <= book.Count; page++)
            {
                Assert.False(book.NeedsRequest(page, true));
            }
            Assert.True(book.NeedsRequest(0, false));
            Assert.False(book.NeedsRequest(1, false));
            Assert.True(book.NeedsRequest(63, false));
            Assert.False(book.NeedsRequest(64, false));
        }

        [Fact]
        public void EmptyReadOnlyBookHasNoRequestablePages()
        {
            var book = new BookPages(0, _ => 6);
            book.Refresh();
            Assert.Equal(0, book.Count);
            Assert.False(book.NeedsRequest(-1, false));
            Assert.False(book.NeedsRequest(0, false));
            book.Flush((_, _) => throw new System.Exception("Unexpected page write"));
        }

        [Fact]
        public void HeaderOnlyBookCanBeEditedWithoutReceivingAnyPages()
        {
            var book = new BookPages(64, _ => 6);
            Assert.Empty(book.Document.Text);
            book.Document.Place(63 * 8, 0, false);
            Assert.True(book.Document.Replace("last page"));
            book.MarkEdited();
            book.Receive(0, []);
            book.Refresh();
            Assert.False(book.Conflict);
            var sent = new Dictionary<int, string[]>();
            book.Flush(sent.TryAdd);
            Assert.Equal(64, Assert.Single(sent).Key);
            Assert.Equal("last page", sent[64][0]);
            book.Flush((_, _) => throw new System.Exception("Repeated a clean page"));
            book.Document.Undo(false);
            book.MarkEdited();
            sent.Clear();
            book.Flush(sent.TryAdd);
            Assert.Equal(64, Assert.Single(sent).Key);
            Assert.All(sent[64], Assert.Empty);
        }

        [Fact]
        public void SparseBookPreservesPositionsAndSendsOnlyChangedPages()
        {
            var book = new BookPages(64, _ => 6);
            book.Receive(40, ["later"]);
            book.Refresh();
            book.Receive(2, ["third"]);
            book.Refresh();
            Assert.Equal("third", book.Document.Text.Split('\n')[16]);
            Assert.Equal("later", book.Document.Text.Split('\n')[320]);
            Assert.False(book.Known(1));
            book.Document.Place(8, 0, false);
            Assert.True(book.Document.Replace("second"));
            book.MarkEdited();
            var sent = new Dictionary<int, string[]>();
            book.Flush(sent.TryAdd);
            Assert.Equal(2, Assert.Single(sent).Key);
            Assert.Equal("second", sent[2][0]);
            book.Receive(1, sent[2]);
            book.Refresh();
            Assert.False(book.Conflict);
            book.Document.Place(16, 0, false);
            Assert.True(book.Document.Replace("new "));
            book.MarkEdited();
            sent.Clear();
            book.Flush(sent.TryAdd);
            Assert.Equal(3, Assert.Single(sent).Key);
            Assert.Equal("new third", sent[3][0]);
        }

        [Fact]
        public void LateNonemptyPageCannotOverwriteAnEditToAnOmittedPage()
        {
            var book = new BookPages(3, _ => 6);
            book.Document.Replace("draft");
            book.MarkEdited();
            book.Receive(0, ["other"]);
            book.Refresh();
            Assert.True(book.Conflict);
            Assert.Equal("draft", book.Document.Text);
            book.Flush((_, _) => throw new System.Exception("Overwrote a late page"));
        }

        [Fact]
        public void SpacePastRightMarginStaysOnItsOriginalPage()
        {
            var book = new BookPages(2, _ => 6);
            string line = new string('x', 26) + " ";
            book.Receive(0, ["", "", "", "", "", "", "", line]);
            book.Receive(1, ["next"]);
            book.Refresh();
            Assert.Equal(27, book.Document.Rows[7].Length);
            book.Document.Place(8, 0, false);
            Assert.True(book.Document.Replace("a "));
            book.MarkEdited();
            var sent = new Dictionary<int, string[]>();
            book.Flush(sent.TryAdd);
            Assert.Equal(2, Assert.Single(sent).Key);
            Assert.Equal("a next", sent[2][0]);
            Assert.Equal(line, book.Original(0)[7]);
        }

        [Fact]
        public void SpacesStillSeparateWordsAndRespectTheWireLimit()
        {
            var doc = new BookDocument(2, _ => 6);
            Assert.True(doc.Replace(new string('a', 26) + " "));
            Assert.Single(doc.Rows);
            Assert.True(doc.Replace("word"));
            Assert.Equal(27, doc.Rows[1].Start);
            Assert.True(doc.Load(new string('a', 24) + " bb"));
            Assert.Equal(25, doc.Rows[1].Start);
            Assert.True(doc.Load(new string(' ', 80)));
            Assert.Equal(79, doc.Rows[0].Length);
            Assert.False(new BookDocument(1, _ => 6).Load(new string('x', 27)));
        }

        [Theory]
        [InlineData("Café", "Zoë")]
        [InlineData("", "作者")]
        [InlineData("界界界界界界界界界界界界界界界界界界界界", "界界界界界界界界界界")]
        public void LegacyFieldsUseFixedUtf8ByteOffsets(string title, string author)
        {
            var writer = new StackDataWriter(16);
            try
            {
                Assert.True(NetClientExt.WriteLegacyBookFields(ref writer, title, author));
                Assert.Equal(90, writer.BytesWritten);
                var reader = new StackDataReader(writer.BufferWritten);
                Assert.True(PacketHandlers.ReadBookFields(ref reader, true, out var first, out var second));
                Assert.Equal((title, author), (first, second));
                Assert.Equal(0, reader.Remaining);
            }
            finally
            {
                writer.Dispose();
            }
        }

        [Fact]
        public void RejectsOversizedLegacyFieldsBeforeWritingAnyBytes()
        {
            var writer = new StackDataWriter(16);
            try
            {
                Assert.False(NetClientExt.WriteLegacyBookFields(ref writer, new string('界', 20) + "x", ""));
                Assert.False(NetClientExt.WriteLegacyBookFields(ref writer, "valid", new string('é', 16)));
                Assert.Equal(0, writer.BytesWritten);
                Assert.True(ModernBookGump.FitsHeader(new string('界', 10), 30));
                Assert.False(ModernBookGump.FitsHeader(new string('界', 11), 30));
                Assert.False(ModernBookGump.FitsHeader("a\0b", 60));
            }
            finally
            {
                writer.Dispose();
            }
        }

        [Fact]
        public void VariableLengthFieldsStillUseUtf8AndRejectTruncatedPackets()
        {
            byte[] fields = [0, 2, 0xC3, 0xA9, 0, 3, 0xE7, 0x95, 0x8C];
            var reader = new StackDataReader(fields);
            Assert.True(PacketHandlers.ReadBookFields(ref reader, false, out var title, out var author));
            Assert.Equal(("é", "界"), (title, author));
            for (int i = 0; i < fields.Length; i++)
            {
                reader = new StackDataReader(fields[..i]);
                Assert.False(PacketHandlers.ReadBookFields(ref reader, false, out _, out _));
            }
            reader = new StackDataReader(new byte[89]);
            Assert.False(PacketHandlers.ReadBookFields(ref reader, true, out _, out _));
        }
    }
}
