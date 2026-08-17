using System;
using System.IO;
using NUnit.Framework;

namespace VRQuickTest.Tests
{
    internal sealed class PathSafetyTests
    {
        private string projectRoot;
        private QuickTestPaths paths;

        [SetUp]
        public void SetUp()
        {
            projectRoot = Path.Combine(Path.GetTempPath(), "VRQuickTestTests", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Path.Combine(projectRoot, "Assets"));
            Directory.CreateDirectory(Path.Combine(projectRoot, "Library"));
            paths = new QuickTestPaths(projectRoot);
            paths.EnsureDirectories();
        }

        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(projectRoot))
            {
                Directory.Delete(projectRoot, true);
            }
        }

        [Test]
        public void OwnedChild_IsAccepted()
        {
            Assert.That(PathSafety.IsInsideOwnedRoot(paths.Apk, paths.Root), Is.True);
        }

        [Test]
        public void OwnedRoot_IsRejectedUnlessExplicitlyAllowed()
        {
            Assert.That(PathSafety.IsInsideOwnedRoot(paths.Root, paths.Root), Is.False);
            Assert.That(PathSafety.IsInsideOwnedRoot(paths.Root, paths.Root, true), Is.True);
        }

        [TestCase("Assets")]
        [TestCase("Library")]
        [TestCase(".")]
        public void ProjectLocations_AreRejected(string relativePath)
        {
            Assert.That(PathSafety.IsInsideOwnedRoot(Path.Combine(projectRoot, relativePath), paths.Root), Is.False);
        }

        [Test]
        public void TraversalIntoAssets_IsRejected()
        {
            var traversal = Path.Combine(paths.Root, "..", "..", "Assets");
            Assert.That(PathSafety.IsInsideOwnedRoot(traversal, paths.Root), Is.False);
        }

        [Test]
        public void FileWithOwnedPrefixButOutsideRoot_IsRejected()
        {
            var sibling = paths.Root + "-Other";
            Assert.That(PathSafety.IsInsideOwnedRoot(Path.Combine(sibling, "file.txt"), paths.Root), Is.False);
        }

        [Test]
        public void CleanAll_PreservesProjectDirectoriesAndDeletesOwnedArtifacts()
        {
            var assetSentinel = Path.Combine(projectRoot, "Assets", "keep.txt");
            var librarySentinel = Path.Combine(projectRoot, "Library", "keep.txt");
            File.WriteAllText(assetSentinel, "keep");
            File.WriteAllText(librarySentinel, "keep");
            File.WriteAllText(paths.Apk, "delete");

            new QuickTestCleanupService(paths, null).CleanAllArtifacts();

            Assert.That(File.Exists(paths.Apk), Is.False);
            Assert.That(File.Exists(assetSentinel), Is.True);
            Assert.That(File.Exists(librarySentinel), Is.True);
        }
    }
}
