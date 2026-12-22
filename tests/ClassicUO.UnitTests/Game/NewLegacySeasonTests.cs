// SPDX-License-Identifier: BSD-2-Clause

using ClassicUO.Game.Managers;
using FluentAssertions;
using Xunit;

namespace ClassicUO.UnitTests.Game
{
    public class NewLegacySeasonTests
    {
        [Theory]
        [InlineData(0, 0x0C9E, 0xA676)] // spring o'hii
        [InlineData(1, 0x0C9E, 0)]      // summer: unchanged
        [InlineData(2, 0x0C9E, 0xA65C)] // fall: a tree, not brambles
        [InlineData(3, 0x0C9E, 0xA669)]
        [InlineData(3, 0x0CD7, 0xA604)] // snowy cedar needles
        [InlineData(3, 0x12B6, 0xA6F4)] // first and last of the yew range
        [InlineData(3, 0x12BD, 0xA6FB)]
        [InlineData(4, 0x0C9E, 0)]      // desolation: unchanged
        public void MapsSeasonalArt(int season, int graphic, int expected)
        {
            NewLegacySeason.GetGraphic((Season)season, (ushort)graphic).Should().Be((ushort)expected);
        }
    }
}
