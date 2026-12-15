// SPDX-License-Identifier: BSD-2-Clause

using ClassicUO.Game.Managers;
using ClassicUO.Game.GameObjects;
using Microsoft.Xna.Framework;
using Xunit;

namespace ClassicUO.UnitTests.Game
{
    public class HousePlotTests
    {
        [Theory]
        [InlineData(1, 0, 0, true, false, true)]
        [InlineData(1, 0, 0, false, true, false)]
        [InlineData(0, 1, 0, false, true, true)]
        [InlineData(0, 1, 0, true, false, false)]
        [InlineData(1, 1, 0, true, true, false)]
        [InlineData(1, 1, 1, true, true, true)]
        public void PerimeterUsesWallSupportFlags(int w, int n, int corner, bool west, bool north, bool expected)
        {
            var info = new ClassicUO.Game.Data.CustomHousePlaceInfo { CanGoW = w, CanGoN = n, CanGoNWS = corner };
            Assert.Equal(expected, HouseCustomizationManager.AllowsEdge(info, west, north));
        }

        [Theory]
        [InlineData(0)]
        [InlineData(5)]
        [InlineData(10)]
        [InlineData(15)]
        public void StairBlocksOnlyCollideOnTheirOwnStory(int offset)
        {
            const int baseZ = -13;
            var block = new Multi(null) { IsCustom = true, Z = (sbyte)(baseZ + offset) };
            Assert.True(HouseCustomizationManager.OccupiesStory(block, baseZ, 1, false));
            Assert.False(HouseCustomizationManager.OccupiesStory(block, baseZ, 2, false));

            block.Z = (sbyte)(baseZ + 17);
            block.State = CUSTOM_HOUSE_MULTI_OBJECT_FLAGS.CHMOF_ROOF;
            Assert.False(HouseCustomizationManager.OccupiesStory(block, baseZ, 1, false));
            Assert.True(HouseCustomizationManager.OccupiesStory(block, baseZ, 1, true));
            Assert.True(HouseCustomizationManager.OccupiesStory(block, baseZ, 2, false));
        }

        [Theory]
        [InlineData(0x181D)]
        [InlineData(0x1828)]
        public void TeleporterNeedsSupportAndDoesNotDisableWall(int graphic)
        {
            var tiles = new ClassicUO.Assets.StaticTiles[0x1829];
            tiles[13].Height = 20;
            var support = new ClassicUO.Game.Data.CustomHousePlaceInfo { Bottom = 1, DirectSupports = 1 };
            var pad = new Multi(null) { IsCustom = true, Graphic = (ushort)graphic, X = 2, Y = 2, Z = 27 };
            var wall = new Multi(null) { IsCustom = true, Graphic = 13, X = 2, Y = 2, Z = 7 };
            var floor = new Multi(null) { IsCustom = true, Graphic = 1305, X = 2, Y = 2, Z = 27 };
            var pieces = new System.Collections.Generic.List<Multi> { pad };
            void Validate() => HouseCustomizationManager.ValidateDesignGrid(pieces,
                new Rectangle(0, 0, 7, 7), 7, 3, tiles, id => id == 13 ? support : null);

            Validate();
            Assert.True(pad.State.HasFlag(CUSTOM_HOUSE_MULTI_OBJECT_FLAGS.CHMOF_INCORRECT_PLACE));

            pad.Z = 7;
            pieces.Add(wall);
            pieces.Add(floor);
            Validate();
            Assert.All(pieces, p => Assert.False(p.State.HasFlag(CUSTOM_HOUSE_MULTI_OBJECT_FLAGS.CHMOF_INCORRECT_PLACE)));
        }

        [Fact]
        public void ShortRoofOnNorthEdgeUsesRoofSupport()
        {
            var roof = new Multi(null)
            {
                IsCustom = true, Graphic = 9984, X = 2, Y = 0, Z = 4,
                State = CUSTOM_HOUSE_MULTI_OBJECT_FLAGS.CHMOF_ROOF
            };
            HouseCustomizationManager.ValidateDesignGrid(new() { roof }, new Rectangle(0, 0, 7, 7),
                7, 3, new ClassicUO.Assets.StaticTiles[9985], _ => null);
            Assert.False(roof.State.HasFlag(CUSTOM_HOUSE_MULTI_OBJECT_FLAGS.CHMOF_INCORRECT_PLACE));
        }

        [Theory]
        [InlineData(100, 200, false, true)]
        [InlineData(100, 201, true, false)]
        [InlineData(101, 200, true, false)]
        [InlineData(101, 201, true, true)]
        [InlineData(107, 209, true, true)]
        [InlineData(108, 209, false, false)]
        [InlineData(107, 210, false, false)]
        [InlineData(107, 210, true, false)]
        public void CheckPlot(int x, int y, bool interior, bool expected)
        {
            var plot = HouseCustomizationManager.GetPlot(new Rectangle(100, 200, 8, 11));
            Assert.Equal(expected, HouseCustomizationManager.InsidePlot(plot, x, y, interior));
        }

        [Theory]
        [InlineData(-3, true, 0)]
        [InlineData(17, true, 1)]
        [InlineData(17, false, 0)]
        [InlineData(37, true, 2)]
        [InlineData(15, false, 0)]
        public void CheckLevel(int z, bool roof, int level)
        {
            Assert.Equal(level, HouseCustomizationManager.DesignLevel(z, roof));
        }

        [Fact]
        public void CtrlOnlyChangesStairErasure()
        {
            Assert.True(HouseCustomizationManager.ShouldGroupStairs(CUSTOM_HOUSE_BUILD_TYPE.CHBT_STAIR, false));
            Assert.False(HouseCustomizationManager.ShouldGroupStairs(CUSTOM_HOUSE_BUILD_TYPE.CHBT_STAIR, true));
            Assert.False(HouseCustomizationManager.ShouldGroupStairs(CUSTOM_HOUSE_BUILD_TYPE.CHBT_ROOF, false));
            Assert.False(HouseCustomizationManager.ShouldGroupStairs(CUSTOM_HOUSE_BUILD_TYPE.CHBT_NORMAL, true));
        }

        [Theory]
        [InlineData("stone tile", "stone tile (0x0519)")]
        [InlineData("stone tile%s%", "stone tile (0x0519)")]
        [InlineData(" ", "0x0519")]
        public void WarningNamesTheFlaggedPiece(string name, string expected)
        {
            var floor = new Multi(null)
            {
                IsCustom = true, Graphic = 0x0519, X = 103, Y = 208, Z = 27,
                State = CUSTOM_HOUSE_MULTI_OBJECT_FLAGS.CHMOF_INCORRECT_PLACE
            };
            string warning = HouseCustomizationManager.GetSupportWarning(
                new[] { floor }, new Rectangle(100, 200, 12, 12), 0, _ => name);
            Assert.Contains($"Check support for {expected} on story 2, tile (4, 9)", warning);
        }

        [Fact]
        public void WarningSkipsHelpersAndLocatesLowRoofOnRaisedFoundation()
        {
            var plot = new Rectangle(100, 200, 8, 10);
            const CUSTOM_HOUSE_MULTI_OBJECT_FLAGS bad = CUSTOM_HOUSE_MULTI_OBJECT_FLAGS.CHMOF_INCORRECT_PLACE;
            var helper = new Multi(null) { IsCustom = true, State = bad | CUSTOM_HOUSE_MULTI_OBJECT_FLAGS.CHMOF_GENERIC_INTERNAL };
            var preview = new Multi(null) { IsCustom = true, State = bad | CUSTOM_HOUSE_MULTI_OBJECT_FLAGS.CHMOF_PREVIEW };
            var roof = new Multi(null) { IsCustom = true, X = 103, Y = 205, Z = 34, State = CUSTOM_HOUSE_MULTI_OBJECT_FLAGS.CHMOF_ROOF };
            var components = new[] { helper, preview, roof };

            Assert.Null(HouseCustomizationManager.GetSupportWarning(components, plot, 10, _ => "bark roof"));
            roof.State |= bad;
            Assert.Contains("story 2, tile (4, 6)", HouseCustomizationManager.GetSupportWarning(components, plot, 10, _ => "bark roof"));
        }
    }
}
