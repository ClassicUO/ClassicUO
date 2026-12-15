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

        [Fact]
        public void WarningSkipsHelpersAndLocatesLowRoofOnRaisedFoundation()
        {
            var plot = new Rectangle(100, 200, 8, 10);
            const CUSTOM_HOUSE_MULTI_OBJECT_FLAGS bad = CUSTOM_HOUSE_MULTI_OBJECT_FLAGS.CHMOF_INCORRECT_PLACE;
            var helper = new Multi(null) { IsCustom = true, State = bad | CUSTOM_HOUSE_MULTI_OBJECT_FLAGS.CHMOF_GENERIC_INTERNAL };
            var preview = new Multi(null) { IsCustom = true, State = bad | CUSTOM_HOUSE_MULTI_OBJECT_FLAGS.CHMOF_PREVIEW };
            var roof = new Multi(null) { IsCustom = true, X = 103, Y = 205, Z = 34, State = CUSTOM_HOUSE_MULTI_OBJECT_FLAGS.CHMOF_ROOF };
            var components = new[] { helper, preview, roof };

            Assert.Null(HouseCustomizationManager.GetSupportWarning(components, plot, 10));
            roof.State |= bad;
            Assert.Contains("story 2, tile (4, 6)", HouseCustomizationManager.GetSupportWarning(components, plot, 10));
        }
    }
}
