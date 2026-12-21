// SPDX-License-Identifier: BSD-2-Clause

using ClassicUO.Game.UI.Controls;
using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace ClassicUO.UnitTests.Game
{
    public class GroupedTextBoxTests
    {
        [Theory]
        [InlineData(0)]
        [InlineData(199)]
        [InlineData(200)]
        [InlineData(239)]
        [InlineData(240)]
        [InlineData(1000)]
        public void ReplyRetainsTheOriginalFieldIdsAndEmptyTail(int length)
        {
            string message = (new string('a', 199) + "  " + new string('界', 799))[..length];
            var entries = new List<Tuple<ushort, string>>();
            GroupedTextBox.Split(entries, 7, 200, 5, message);
            Assert.Equal(5, entries.Count);
            for (int i = 0; i < entries.Count; i++)
            {
                Assert.Equal(7 + i, entries[i].Item1);
                Assert.InRange(entries[i].Item2.Length, 0, 200);
            }
            Assert.Equal(message, string.Concat(entries.Select(part => part.Item2)));
        }
    }
}
