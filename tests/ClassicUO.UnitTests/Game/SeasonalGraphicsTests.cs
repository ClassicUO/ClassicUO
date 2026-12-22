// SPDX-License-Identifier: BSD-2-Clause

using ClassicUO.Assets;
using ClassicUO.Game.Data;
using ClassicUO.Game.Managers;
using ClassicUO.Game.Scenes;
using Xunit;

namespace ClassicUO.UnitTests.Game
{
    public class SeasonalGraphicsTests
    {
        [Fact]
        public void CharacterListBitDoesNotReplaceExistingFlags()
        {
            var features = new ClientFeatures();
            const CharacterListFlags original = CharacterListFlags.CLF_SAMURAI_NINJA | CharacterListFlags.CLF_ELVEN_RACE | CharacterListFlags.CLF_CONTEXT_MENU;
            features.SetFlags(original | (CharacterListFlags)0x10000);
            Assert.True(features.SeasonalGraphics);
            Assert.True(features.PopupEnabled);
            Assert.Equal(original, features.Flags & ~CharacterListFlags.CLF_SEASONAL_GRAPHICS);
            features.SetFlags(original);
            Assert.False(features.SeasonalGraphics);
        }

        [Theory]
        [InlineData(Season.Fall, 0x0C9E, 0x0D3F, 0xA65C)]
        [InlineData(Season.Fall, 0x0CE9, 0x0D3F, 0x0CE9)]
        [InlineData(Season.Fall, 0x0CEA, 0x0D40, 0x0CEA)]
        [InlineData(Season.Fall, 0x0D3F, 0x0D3F, 0x0D3F)]
        [InlineData(Season.Fall, 0x0C9E, 0x1234, 0x1234)]
        [InlineData(Season.Fall, 0x0CDB, 0x0CDC, 0xA660)]
        [InlineData(Season.Winter, 0x0CD7, 0x0CD7, 0xA604)]
        [InlineData(Season.Winter, 0x0CD9, 0x0CD9, 0xA605)]
        [InlineData(Season.Desolation, 0x0CEA, 0x0D3F, 0x0D3F)]
        public void ResolvesSeasonalGraphics(object season, ushort graphic, ushort normal, ushort expected)
        {
            Assert.Equal(expected, SeasonManager.GetSeasonalVariant((Season)season, graphic, normal));
        }

        [Fact]
        public void DefaultFallStillUsesBrambleArt()
        {
            Assert.Equal(0x0D3F, SeasonManager.GetSeasonGraphic(Season.Fall, 0x0C9E, false));
        }

        [Theory]
        [InlineData(0x0CD7, true)]
        [InlineData(0x0CD9, true)]
        [InlineData(0xA604, true)]
        [InlineData(0xA605, true)]
        [InlineData(0x30A5, false)]
        [InlineData(0x30A6, true)]
        [InlineData(0x30AE, true)]
        [InlineData(0x30AF, false)]
        [InlineData(0x0CDB, false)]
        public void OnlyEvergreensSurviveWinter(ushort graphic, bool evergreen)
        {
            var tile = new StaticTiles { Flags = TileFlag.Foliage };
            Assert.Equal(evergreen, GameScene.IsFoliageVisibleAtSeason(ref tile, graphic, Season.Winter, true));
            Assert.False(GameScene.IsFoliageVisibleAtSeason(ref tile, graphic, Season.Winter, false));
            Assert.False(GameScene.IsFoliageVisibleAtSeason(ref tile, graphic, Season.Desolation, true));
            Assert.True(GameScene.IsFoliageVisibleAtSeason(ref tile, graphic, Season.Fall, true));
        }
    }
}
