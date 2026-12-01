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
        public void MalformedMapOneIsDiagnosedWithoutBreakingMapZero()
        {
            CreateFile("map0.mul", 196);
            CreateFile("staidx0.mul", 12);
            CreateFile("statics0.mul", 0);
            CreateFile("map1.mul", 196);
            CreateFile("staidx1.mul", 24);
            CreateFile("statics1.mul", 0);
            var maps = Load("8,8;8,8");
            maps.LoadMap(0);
            var error = Assert.Throws<InvalidDataException>(() => maps.LoadMap(1));
            Assert.Contains("map1", error.Message);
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
            Assert.Throws<InvalidDataException>(() => maps.LoadMap(0));
            Assert.Null(maps.BlockData[0]);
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
            Assert.Contains("map0", error.Message);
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
