// SPDX-License-Identifier: BSD-2-Clause

using ClassicUO.Game.UI.Controls;
using ClassicUO.IO;
using ClassicUO.Network;
using System;
using System.Collections.Generic;
using Xunit;

namespace ClassicUO.UnitTests.Game
{
    public class LongTextBoxTests
    {
        [Theory]
        [InlineData(0)]
        [InlineData(239)]
        [InlineData(240)]
        [InlineData(1000)]
        [InlineData(4096)]
        public void LongResponseUsesOneIdAndOneUnicodeString(int length)
        {
            string message = (new string('a', 199) + "  " + new string('界', 3895))[..length];
            var writer = new StackDataWriter(64);
            try
            {
                NetClientExt.WriteGumpEntries(ref writer, [Tuple.Create((ushort)7, message)]);
                var reader = new StackDataReader(writer.BufferWritten);
                Assert.Equal(1u, reader.ReadUInt32BE());
                Assert.Equal(7, reader.ReadUInt16BE());
                Assert.Equal(length, reader.ReadUInt16BE());
                Assert.Equal(message, reader.ReadUnicodeBE(length));
                Assert.Equal(0, reader.Remaining);
            }
            finally
            {
                writer.Dispose();
            }
        }

        [Theory]
        [InlineData(true, "one\n\n   two\nthree\n")]
        [InlineData(false, "one     two three ")]
        public void PasteRespectsServerLineBreakMode(bool paragraphs, string expected)
        {
            Assert.Equal(expected, LongTextBox.NormalizeInput("one\r\n\r\n\ttwo\rthree\n", paragraphs));
        }

        [Fact]
        public void ParagraphsFitOneFullLengthReplyAfterNormalization()
        {
            string text = LongTextBox.NormalizeInput("a\r\n\r\n" + new string('b', 4093), true);
            var writer = new StackDataWriter(64);
            try
            {
                NetClientExt.WriteGumpEntries(ref writer, [Tuple.Create((ushort)7, text)]);
                var reader = new StackDataReader(writer.BufferWritten);
                Assert.Equal(1u, reader.ReadUInt32BE());
                Assert.Equal(7, reader.ReadUInt16BE());
                Assert.Equal(4096, reader.ReadUInt16BE());
                Assert.Equal("a\n\n" + new string('b', 4093), reader.ReadUnicodeBE(4096));
                Assert.Equal(0, reader.Remaining);
            }
            finally
            {
                writer.Dispose();
            }
        }

        [Theory]
        [InlineData("", false)]
        [InlineData("longtextlines 4096", true)]
        [InlineData("longtextlines 4096 1", true)]
        [InlineData("longtextlines 4097", false)]
        [InlineData("longtext 1000", true)]
        [InlineData("longtext 1000 5", true)]
        [InlineData("longtext 1000 0", false)]
        [InlineData("longtext 4097", false)]
        [InlineData("other 1000", false)]
        public void RequiresExplicitBoundedOptIn(string suffix, bool expected)
        {
            var parts = new List<string>("textentrylimited 10 10 400 100 0 7 0 200".Split(' '));
            parts.AddRange(suffix.Split(' ', StringSplitOptions.RemoveEmptyEntries));
            Assert.Equal(expected, LongTextBox.TryGetLimits(parts, out _, out _));
        }
    }
}
