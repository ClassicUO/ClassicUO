// SPDX-License-Identifier: BSD-2-Clause

using ClassicUO.Assets;
using ClassicUO.Game;
using ClassicUO.Game.Managers;
using ClassicUO.Game.Scenes;
using ClassicUO.IO;
using ClassicUO.Network;
using Xunit;

namespace ClassicUO.UnitTests.Game
{
    public class WinterFoliageTests
    {
        private static bool Visible(ushort graphic, WinterFoliage mode, Season season = Season.Winter,
            TileFlag flags = TileFlag.Foliage)
        {
            var data = new StaticTiles { Flags = flags };
            return GameScene.IsFoliageVisibleAtSeason(ref data, graphic, season, mode);
        }

        [Fact]
        public void EvergreensIncludeEveryTallPineStripAndBothCedarVariants()
        {
            for (ushort id = 0x30A6; id <= 0x30AE; id++)
            {
                Assert.True(Visible(id, WinterFoliage.Evergreens));
            }

            foreach (ushort id in new ushort[] { 0x0CD7, 0x0CD9, 0xA604, 0xA605 })
            {
                Assert.True(Visible(id, WinterFoliage.Evergreens));
                Assert.False(Visible(id, WinterFoliage.Default));
            }

            Assert.False(Visible(0x30A5, WinterFoliage.Evergreens));
            Assert.False(Visible(0x30AF, WinterFoliage.Evergreens));
            Assert.False(Visible(0x0CDB, WinterFoliage.Evergreens));
            Assert.True(Visible(0x0CDB, WinterFoliage.All));
            Assert.False(Visible(0x0CD7, (WinterFoliage)99));
        }

        [Fact]
        public void OtherSeasonsAndExemptTilesKeepTheirOriginalVisibility()
        {
            foreach (var mode in System.Enum.GetValues<WinterFoliage>())
            {
                Assert.True(Visible(0x0CD7, mode, Season.Spring));
                Assert.True(Visible(0x0CD7, mode, Season.Summer));
                Assert.True(Visible(0x0CD7, mode, Season.Fall));
                Assert.False(Visible(0x0CD7, mode, Season.Desolation));
                Assert.True(Visible(0x0CD6, mode, Season.Winter, 0));
                Assert.True(Visible(0x0CD7, mode, Season.Winter, TileFlag.Foliage | TileFlag.MultiMovable));
            }
        }

        [Fact]
        public void ServerCanChangeAndResetFoliageWithoutChangingTheSeason()
        {
            var world = new World();
            Assert.Equal(WinterFoliage.Default, world.WinterFoliage);
            foreach (byte mode in new byte[] { 1, 2, 0 })
            {
                var reader = new StackDataReader(new byte[] { 0x57, 0x46, mode });
                PacketHandlers.ClassicUOCommand(world, ref reader);
                Assert.Equal((WinterFoliage)mode, world.WinterFoliage);
                Assert.Equal(Season.Summer, world.Season);
            }
        }

        [Fact]
        public void ClearingTheWorldRestoresTheDefaultForTheNextServer()
        {
            var world = new World { WinterFoliage = WinterFoliage.All };
            world.SetNoAutumnBrambles(true);
            world.Clear();
            Assert.Equal(WinterFoliage.Default, world.WinterFoliage);
            Assert.False(world.NoAutumnBrambles);
        }

        [Fact]
        public void AutumnPacketsAreIndependentAndRejectInvalidValues()
        {
            var world = new World { WinterFoliage = WinterFoliage.All };
            Assert.False(world.NoAutumnBrambles);
            foreach (byte value in new byte[] { 1, 1, 2, 255, 0 })
            {
                var reader = new StackDataReader(new byte[] { 0x4E, 0x42, value });
                PacketHandlers.ClassicUOCommand(world, ref reader);
                Assert.Equal(value != 0, world.NoAutumnBrambles);
                Assert.Equal(WinterFoliage.All, world.WinterFoliage);
            }
        }

        [Theory]
        [InlineData(0x0CE9, 0x0D3F)]
        [InlineData(0x0C9E, 0x0D3F)]
        [InlineData(0x0CEA, 0x0D40)]
        public void AutumnBrambleSubstitutionsCanUseTheSummerGraphic(ushort original, ushort bramble)
        {
            Assert.Equal(bramble, SeasonManager.GetSeasonGraphic(Season.Fall, original, false));
            Assert.Equal(SeasonManager.GetSeasonGraphic(Season.Summer, original, false),
                SeasonManager.GetSeasonGraphic(Season.Fall, original, true));
        }

        [Fact]
        public void OriginalBramblesOtherAutumnPlantsAndDesolationRemainUnchanged()
        {
            Assert.Equal(0x0D3F, SeasonManager.GetSeasonGraphic(Season.Fall, 0x0D3F, true));
            Assert.Equal(0x0D40, SeasonManager.GetSeasonGraphic(Season.Fall, 0x0D40, true));
            Assert.Equal(0x0CDC, SeasonManager.GetSeasonGraphic(Season.Fall, 0x0CDB, true));
            Assert.Equal(0x0D3F, SeasonManager.GetSeasonGraphic(Season.Desolation, 0x0CEA, true));
        }

        [Fact]
        public void InvalidOrUnknownExtensionsDoNotReplaceTheActiveMode()
        {
            var world = new World { WinterFoliage = WinterFoliage.Evergreens };
            foreach (var bytes in new byte[][]
            {
                [], [0x57], [0x57, 0x46], [0x57, 0x46, 0xFF], [0x57, 0x46, 2, 0], [0x57, 0x47, 2]
            })
            {
                var reader = new StackDataReader(bytes);
                PacketHandlers.ClassicUOCommand(world, ref reader);
                Assert.Equal(WinterFoliage.Evergreens, world.WinterFoliage);
            }
        }
    }
}
