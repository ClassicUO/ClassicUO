// SPDX-License-Identifier: BSD-2-Clause

using ClassicUO.Game;
using ClassicUO.Game.GameObjects;
using ClassicUO.Game.Managers;
using ClassicUO.Game.Map;
using Xunit;

namespace ClassicUO.UnitTests.Game.Managers
{
    // Regression tests for smooth boat movement desyncing deck items/mobiles
    // from their world tile (issue #1887). The map is simulated with a single
    // Chunk so the tile logic can run without the UO data files.
    public class BoatMovingManagerTests
    {
        [Fact]
        public void MobileIsAlwaysReinsertedOnCommit()
        {
            var world = new World();
            var mobile = Mobile.Create(world, 0x1);

            Assert.True(BoatMovingManager.BelongsOnWorldTile(mobile));

            world.Clear();
        }

        [Fact]
        public void GroundItemIsReinsertedOnCommit()
        {
            var world = new World();
            var item = Item.Create(world, 0x2);

            Assert.True(item.OnGround);
            Assert.True(BoatMovingManager.BelongsOnWorldTile(item));

            world.Clear();
        }

        [Fact]
        public void ContainedItemIsNotDroppedOnTheGround()
        {
            var world = new World();
            var item = Item.Create(world, 0x3);
            // picked up / stowed while the step was deferred
            item.Container = 0x40000001;

            Assert.False(item.OnGround);
            Assert.False(BoatMovingManager.BelongsOnWorldTile(item));

            world.Clear();
        }

        [Fact]
        public void LoneDeckEntityHasNoTileLinksButFollowsReinsert()
        {
            var world = new World();
            var chunk = new Chunk(world);

            var mobile = Mobile.Create(world, 0x4);
            mobile.AddToTile(chunk, 2, 2);

            // the solitary occupant of a tile has no previous/next links, so the
            // old `TPrevious != null || TNext != null` guard skipped the reinsert
            // and left it stranded off the chunk it moved onto
            Assert.Null(mobile.TPrevious);
            Assert.Null(mobile.TNext);
            Assert.Same(mobile, chunk.GetHeadObject(2, 2));

            // an unconditional reinsert (what SetInWorldTile does) relocates it to
            // the tile the boat step moved it to
            mobile.AddToTile(chunk, 4, 4);
            Assert.Same(mobile, chunk.GetHeadObject(4, 4));

            world.Clear();
        }
    }
}
