using System;
using System.IO;
using ClassicUO.Assets;
using ClassicUO.IO;
using ClassicUO.Utility;
using Xunit;

namespace ClassicUO.UnitTests.Assets
{
    public class MapLoaderTests : IDisposable
    {
        private readonly string _directory = Path.Combine(Path.GetTempPath(), "cuo-map-" + Guid.NewGuid());
        private UOFileManager _manager;

        public MapLoaderTests() => Directory.CreateDirectory(_directory);

        public void Dispose()
        {
            _manager?.Maps.Dispose();
            MapLoader.MAPS_COUNT = 6;
            Directory.Delete(_directory, true);
        }

        private void CreateFile(string name, long length)
        {
            using var file = File.Create(Path.Combine(_directory, name));
            file.SetLength(length);
        }

        private void WriteAt(string name, long offset, byte[] bytes)
        {
            using var file = File.OpenWrite(Path.Combine(_directory, name));
            file.Position = offset;
            file.Write(bytes);
        }

        private void WriteStatic(string suffix, int block, ushort graphic)
        {
            WriteAt($"staidx{suffix}.mul", block * 12L, new byte[] { 0, 0, 0, 0, 7, 0, 0, 0, 0, 0, 0, 0 });
            WriteAt($"statics{suffix}.mul", 0, new byte[] { (byte)graphic, (byte)(graphic >> 8), 0, 0, 0, 0, 0 });
        }

        private static ushort ReadStatic(IndexMap index)
        {
            index.StaticFile.Seek((long)index.StaticAddress, SeekOrigin.Begin);
            return index.StaticFile.Read<StaticsBlock>().Color;
        }

        private static uint ReadTerrain(IndexMap index)
        {
            index.MapFile.Seek((long)index.MapAddress, SeekOrigin.Begin);
            return index.MapFile.ReadUInt32();
        }

        private void CreateUop(int facet, bool x = false)
        {
            string suffix = x ? "x" : "";
            using var writer = new BinaryWriter(File.Create(Path.Combine(_directory, $"map{facet}{suffix}LegacyMUL.uop")));
            writer.Write(0x50594Du); writer.Write(5u); writer.Write(0u); writer.Write(28L);
            writer.Write(1u); writer.Write(1); writer.Write(1); writer.Write(0L);
            writer.Write(74L); writer.Write(0); writer.Write(196); writer.Write(196);
            writer.Write(UOFileUop.CreateHash($"build/map{facet}legacymul/00000000.dat"));
            writer.Write(0u); writer.Write((short)0); writer.Write(new byte[196]);
        }

        private MapLoader Load(string layouts = null)
        {
            _manager = new UOFileManager(ClientVersion.CV_7000, _directory);
            _manager.Maps.MapsLayouts = layouts;
            _manager.Maps.Load();
            return _manager.Maps;
        }

        [Fact]
        public void ExtraMapZeroBlockPreservesDefaultGeometryAndTerrain()
        {
            const int blocks = 896 * 512;
            CreateFile("map0.mul", (blocks + 1L) * 196);
            CreateFile("staidx0.mul", blocks * 12L);
            CreateFile("statics0.mul", 7);
            WriteAt("map0.mul", (blocks - 1L) * 196, BitConverter.GetBytes(0x12345678u));
            WriteStatic("0", blocks - 1, 0x1234);
            var maps = Load();
            maps.LoadMap(0);
            Assert.Equal(7168, maps.MapsDefaultSize[0, 0]);
            Assert.Equal(blocks, maps.BlockData[0].Length);
            Assert.Equal(0x12345678u, ReadTerrain(maps.BlockData[0][blocks - 1]));
            Assert.Equal(0x1234, ReadStatic(maps.BlockData[0][blocks - 1]));
        }

        [Fact]
        public void ShortMapTwoIndexKeepsTerrainAndCompleteStatics()
        {
            CreateFile("map2.mul", 3 * 196);
            CreateFile("staidx2.mul", 12 + 5);
            CreateFile("statics2.mul", 7);
            WriteAt("map2.mul", 2 * 196, BitConverter.GetBytes(0x22334455u));
            WriteStatic("2", 0, 0x2345);
            var maps = Load("8,8;8,8;24,8");
            maps.LoadMap(2);
            Assert.Equal(3, maps.BlockData[2].Length);
            Assert.Equal(0x2345, ReadStatic(maps.BlockData[2][0]));
            Assert.Equal(0u, maps.BlockData[2][1].StaticCount);
            Assert.Equal(0u, maps.BlockData[2][2].StaticCount);
            Assert.Equal(0x22334455u, ReadTerrain(maps.BlockData[2][2]));
        }

        [Fact]
        public void MapOneWithoutIndexUsesMapZeroStaticsAndOwnTerrain()
        {
            CreateFile("map0.mul", 196);
            CreateFile("map1.mul", 196);
            CreateFile("staidx0.mul", 12);
            CreateFile("statics0.mul", 7);
            WriteAt("map1.mul", 0, BitConverter.GetBytes(0x11223344u));
            WriteStatic("0", 0, 0x3456);
            var maps = Load("8,8;8,8");
            maps.LoadMap(1);
            Assert.NotSame(maps.GetMapFile(0), maps.GetMapFile(1));
            Assert.Equal(0x11223344u, ReadTerrain(maps.BlockData[1][0]));
            Assert.Equal(0x3456, ReadStatic(maps.BlockData[1][0]));
        }

        [Fact]
        public void OneByteXIndexDoesNotReadPartialRecordAndNormalStaticsReturn()
        {
            CreateFile("map0.mul", 196);
            CreateFile("map0x.mul", 196);
            CreateFile("staidx0.mul", 12);
            CreateFile("staidx0x.mul", 1);
            CreateFile("statics0.mul", 7);
            WriteStatic("0", 0, 0x4567);
            WriteAt("map0x.mul", 0, BitConverter.GetBytes(0x55667788u));
            var maps = Load("8,8");
            maps.LoadMap(0);
            Assert.Equal(0x4567, ReadStatic(maps.BlockData[0][0]));
            maps.LoadMap(0, true);
            Assert.Equal(0x55667788u, ReadTerrain(maps.BlockData[0][0]));
            Assert.Equal(0u, maps.BlockData[0][0].StaticCount);
            maps.LoadMap(0);
            Assert.Equal(0x4567, ReadStatic(maps.BlockData[0][0]));
        }

        [Fact]
        public void LegacyMapZeroOverridesWiderLayoutAsUpstream()
        {
            const int blocks = 768 * 512;
            CreateFile("map0.mul", blocks * 196L);
            CreateFile("staidx0.mul", blocks * 12L);
            CreateFile("statics0.mul", 7);
            WriteAt("map0.mul", (blocks - 1L) * 196, BitConverter.GetBytes(0x66778899u));
            WriteStatic("0", blocks - 1, 0x5678);
            var maps = Load("7168,4096");
            maps.LoadMap(0);
            Assert.Equal(6144, maps.MapsDefaultSize[0, 0]);
            Assert.Equal(blocks, maps.BlockData[0].Length);
            Assert.Equal(0x66778899u, ReadTerrain(maps.BlockData[0][blocks - 1]));
            Assert.Equal(0x5678, ReadStatic(maps.BlockData[0][blocks - 1]));
        }

        [Fact]
        public void LegacyMapZeroDoesNotOverrideExplicitMapOneWidth()
        {
            const int map0Blocks = 768 * 512;
            const int map1Blocks = 896 * 512;
            CreateFile("map0.mul", map0Blocks * 196L);
            CreateFile("staidx0.mul", map0Blocks * 12L);
            CreateFile("statics0.mul", 0);
            CreateFile("map1.mul", map1Blocks * 196L);
            CreateFile("staidx1.mul", map1Blocks * 12L);
            CreateFile("statics1.mul", 7);
            WriteAt("map1.mul", (map1Blocks - 1L) * 196, BitConverter.GetBytes(0x13572468u));
            WriteStatic("1", map1Blocks - 1, 0x2468);
            var maps = Load("7168,4096;7168,4096");
            maps.LoadMap(1);
            Assert.Equal(6144, maps.MapsDefaultSize[0, 0]);
            Assert.Equal(7168, maps.MapsDefaultSize[1, 0]);
            Assert.Equal(map1Blocks, maps.BlockData[1].Length);
            Assert.Equal(0x13572468u, ReadTerrain(maps.BlockData[1][map1Blocks - 1]));
            Assert.Equal(0x2468, ReadStatic(maps.BlockData[1][map1Blocks - 1]));
        }

        [Fact]
        public void StaticOnlyXSwitchInvalidatesCachedBlocks()
        {
            CreateFile("map0.mul", 196);
            CreateFile("staidx0.mul", 12);
            CreateFile("staidx0x.mul", 12);
            CreateFile("statics0.mul", 7);
            CreateFile("statics0x.mul", 7);
            WriteStatic("0", 0, 0x1234);
            WriteStatic("0x", 0, 0x5678);
            var maps = Load("8,8");
            var terrain = maps.GetMapFile(0);
            maps.LoadMap(0);
            Assert.Equal(0x1234, ReadStatic(maps.BlockData[0][0]));
            maps.LoadMap(0, true);
            Assert.Same(terrain, maps.GetMapFile(0));
            Assert.Equal(0x5678, ReadStatic(maps.BlockData[0][0]));
            maps.LoadMap(0);
            Assert.Equal(0x1234, ReadStatic(maps.BlockData[0][0]));
        }

        [Fact]
        public void LoadsAnotherFacetWhenMapZeroIsMissing()
        {
            CreateFile("map2.mul", 196);
            var maps = Load();
            Assert.Null(maps.GetMapFile(0));
            Assert.NotNull(maps.GetMapFile(2));
        }

        [Fact]
        public void SingleExplicitLayoutDoesNotRequireMapOne()
        {
            CreateFile("map0.mul", 196);
            CreateFile("staidx0.mul", 12);
            CreateFile("statics0.mul", 0);
            var maps = Load("8,8");
            maps.LoadMap(0);
            Assert.Equal(8, maps.MapsDefaultSize[0, 0]);
            Assert.Single(maps.BlockData[0]);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void MissingOrEmptyMapOneUsesMapZeroAndItsDimensions(bool empty)
        {
            CreateFile("map0.mul", 392);
            CreateFile("staidx0.mul", 24);
            CreateFile("statics0.mul", 0);
            if (empty) CreateFile("map1.mul", 0);
            var maps = Load("16,8;8,8");
            maps.LoadMap(1);
            Assert.Same(maps.GetMapFile(0), maps.GetMapFile(1));
            Assert.Equal(16, maps.MapsDefaultSize[1, 0]);
            Assert.Equal(2, maps.BlockData[1].Length);
        }

        [Fact]
        public void LongerStaticIndexDoesNotBreakOtherMaps()
        {
            CreateFile("map0.mul", 196);
            CreateFile("staidx0.mul", 12);
            CreateFile("statics0.mul", 0);
            CreateFile("map1.mul", 196);
            CreateFile("staidx1.mul", 24);
            CreateFile("statics1.mul", 0);
            var maps = Load("8,8;8,8");
            maps.LoadMap(0);
            maps.LoadMap(1);
            Assert.Single(maps.BlockData[1]);
            Assert.Single(maps.BlockData[0]);
        }

        [Theory]
        [InlineData(0)]
        [InlineData(11)]
        [InlineData(24)]
        public void InvalidStaticIndexDoesNotReadOutOfBounds(int indexLength)
        {
            CreateFile("map0.mul", 196);
            CreateFile("staidx0.mul", indexLength);
            CreateFile("statics0.mul", 0);
            var maps = Load("8,8");
            maps.LoadMap(0);
            Assert.Equal(0u, maps.BlockData[0][0].StaticCount);
        }

        [Fact]
        public void EmptyMapZeroIsNotUsedAsFallback()
        {
            CreateFile("map0.mul", 0);
            var maps = Load("8,8;8,8");
            Assert.Null(maps.GetMapFile(1));
            Assert.Throws<FileNotFoundException>(() => maps.LoadMap(1));
        }

        [Fact]
        public void MissingMapOneDoesNotHideInvalidMapZero()
        {
            CreateFile("map0.mul", 195);
            CreateFile("staidx0.mul", 12);
            CreateFile("statics0.mul", 0);
            var maps = Load("8,8;8,8");
            var error = Assert.Throws<InvalidDataException>(() => maps.LoadMap(1));
            Assert.Contains("map", error.Message);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void EmptyUopFallsBackButMalformedUopDoesNot(bool malformed)
        {
            CreateFile("MainMisc.uop", 0);
            CreateFile("map0.mul", 196);
            CreateFile("staidx0.mul", 12);
            CreateFile("statics0.mul", 0);
            CreateFile("map1LegacyMUL.uop", malformed ? 4 : 0);
            var maps = Load("8,8;8,8");
            maps.LoadMap(0);
            if (malformed)
            {
                var error = Assert.Throws<InvalidDataException>(() => maps.LoadMap(1));
                Assert.Contains("map1", error.Message);
            }
            else
            {
                maps.LoadMap(1);
                Assert.Same(maps.GetMapFile(0), maps.GetMapFile(1));
            }
        }

        [Fact]
        public void ReloadReleasesOldFilesAndRecomputesWidth()
        {
            CreateFile("map0.mul", 768L * 512 * 196);
            CreateFile("staidx0.mul", 768L * 512 * 12);
            CreateFile("statics0.mul", 0);
            var maps = Load();
            Assert.Equal(6144, maps.MapsDefaultSize[0, 0]);
            maps.ClearResources();
            CreateFile("map0.mul", 896L * 512 * 196);
            CreateFile("staidx0.mul", 896L * 512 * 12);
            maps.Load();
            Assert.Equal(7168, maps.MapsDefaultSize[0, 0]);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void MalformedOrTruncatedMapOneXDoesNotPreventOtherMaps(bool validMagic)
        {
            CreateFile("MainMisc.uop", 0);
            for (int i = 0; i < 2; i++)
            {
                CreateUop(i);
                CreateFile($"staidx{i}.mul", 12);
                CreateFile($"statics{i}.mul", 0);
            }
            string path = Path.Combine(_directory, "map1xLegacyMUL.uop");
            File.WriteAllBytes(path, BitConverter.GetBytes(validMagic ? 0x50594Du : 0u));
            var maps = Load("8,8;8,8");
            using (File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) { }
            maps.LoadMap(0);
            maps.LoadMap(1);
            Assert.Single(maps.BlockData[0]);
            Assert.Single(maps.BlockData[1]);
            var error = Assert.Throws<InvalidDataException>(() => maps.LoadMap(1, true));
            Assert.Contains("map1x", error.Message);
            Assert.Single(maps.BlockData[0]);
            Assert.Single(maps.BlockData[1]);
            CreateUop(1, true);
            maps.Load();
            maps.LoadMap(1, true);
            Assert.Single(maps.BlockData[1]);
        }

        [Theory]
        [InlineData(0)]
        [InlineData(1)]
        [InlineData(2)]
        public void MapOneXSelectsValidOrFallsBackForMissingAndEmpty(int kind)
        {
            CreateFile("MainMisc.uop", 0);
            for (int i = 0; i < 2; i++)
            {
                CreateUop(i);
                CreateFile($"staidx{i}.mul", 12);
                CreateFile($"statics{i}.mul", 0);
            }
            if (kind == 1) CreateFile("map1xLegacyMUL.uop", 0);
            if (kind == 2) CreateUop(1, true);
            var maps = Load("8,8;8,8");
            var normal = maps.GetMapFile(1);
            maps.LoadMap(1, true);
            if (kind == 2) Assert.NotSame(normal, maps.GetMapFile(1));
            else Assert.Same(normal, maps.GetMapFile(1));
            Assert.Single(maps.BlockData[1]);
        }

        [Fact]
        public void UopWidthUsesIndexRatherThanContainerLength()
        {
            CreateFile("MainMisc.uop", 0);
            using (var writer = new BinaryWriter(File.Create(Path.Combine(_directory, "map0LegacyMUL.uop"))))
            {
                writer.Write(0x50594Du); writer.Write(5u); writer.Write(0u); writer.Write(28L);
                writer.Write(1u); writer.Write(1); writer.Write(1); writer.Write(0L);
                writer.Write(74L); writer.Write(0); writer.Write(196); writer.Write(196);
                writer.Write(UOFileUop.CreateHash("build/map0legacymul/00000000.dat"));
                writer.Write(0u); writer.Write((short)0); writer.Write(new byte[196]);
            }
            CreateFile("staidx0.mul", 12);
            CreateFile("statics0.mul", 0);
            var maps = Load("8,8");
            maps.LoadMap(0);
            Assert.Single(maps.BlockData[0]);
            Assert.IsType<UOFileUop>(maps.GetMapFile(0));
        }
    }
}
