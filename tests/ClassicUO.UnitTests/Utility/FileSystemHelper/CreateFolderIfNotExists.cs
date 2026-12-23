using System;
using System.IO;
using FluentAssertions;
using Xunit;

namespace ClassicUO.UnitTests.Utility.FileSystemHelper
{
    public class CreateFolderIfNotExists
    {
        [Fact]
        public void When_ValidPath_Provided_Directories_Will_BeCreated_And_Valid_Path_Returned()
        {
            var tempPath = Path.Combine(Path.GetTempPath(), nameof(CreateFolderIfNotExists));

            var createdPath = ClassicUO.Utility.FileSystemHelper.CreateFolderIfNotExists(tempPath, "Part1", "Part2");

            createdPath.Should().BeEquivalentTo(Path.Combine(tempPath, "Part1", "Part2"));

            Directory.Delete(tempPath, true);
        }

        [Theory]
        [InlineData("Server", "Name ", "Name")]
        [InlineData("Server", "Name.", "Name")]
        [InlineData("Server", "Name . ", "Name")]
        [InlineData("Server ", "Name", "Name")]
        public void When_Part_Ends_With_Space_Or_Dot_Returned_Path_Is_Usable(string server, string name, string windowsName)
        {
            var tempPath = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());

            try
            {
                var createdPath = ClassicUO.Utility.FileSystemHelper.CreateFolderIfNotExists(tempPath, server, name);

                File.WriteAllText(Path.Combine(createdPath, "macros.xml"), "");

                // Windows drops the trailing characters of the last part only, other systems keep them all
                createdPath.Should().Be(Path.Combine(tempPath, server, OperatingSystem.IsWindows() ? windowsName : name));
            }
            finally
            {
                Directory.Delete(tempPath, true);
            }
        }
    }
}