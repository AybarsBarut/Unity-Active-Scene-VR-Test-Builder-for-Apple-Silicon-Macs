using System;
using System.IO;

namespace VRQuickTest
{
    internal sealed class QuickTestCleanupService
    {
        private readonly QuickTestPaths paths;
        private readonly QuickTestLogger logger;

        public QuickTestCleanupService(QuickTestPaths paths, QuickTestLogger logger)
        {
            this.paths = paths ?? throw new ArgumentNullException(nameof(paths));
            this.logger = logger;
        }

        public void CleanLastBuild()
        {
            EnsureOwnedRootHasNoReparsePoint();
            DeleteFile(paths.Apk);
            DeleteFile(paths.FingerprintFile);
            logger?.Info("Last QuickTest build was removed.");
        }

        public void CleanAllArtifacts()
        {
            EnsureOwnedRootHasNoReparsePoint();
            if (!PathSafety.IsInsideOwnedRoot(paths.Root, paths.Root, true))
            {
                throw new InvalidOperationException("QuickTest root failed its safety validation.");
            }

            if (!Directory.Exists(paths.Root))
            {
                return;
            }

            foreach (var entry in Directory.GetFileSystemEntries(paths.Root))
            {
                DeleteEntry(entry);
            }

        }

        private void DeleteEntry(string path)
        {
            if (!PathSafety.IsInsideOwnedRoot(path, paths.Root))
            {
                throw new InvalidOperationException($"Refusing to delete a path outside the QuickTest root: {path}");
            }

            if (File.Exists(path))
            {
                DeleteFile(path);
                return;
            }

            if (!Directory.Exists(path))
            {
                return;
            }

            var attributes = File.GetAttributes(path);
            if ((attributes & FileAttributes.ReparsePoint) != 0)
            {
                Directory.Delete(path, false);
                return;
            }

            foreach (var child in Directory.GetFileSystemEntries(path))
            {
                DeleteEntry(child);
            }

            Directory.Delete(path, false);
        }

        private void DeleteFile(string path)
        {
            if (!PathSafety.IsInsideOwnedRoot(path, paths.Root))
            {
                throw new InvalidOperationException($"Refusing to delete a file outside the QuickTest root: {path}");
            }

            if (!File.Exists(path))
            {
                return;
            }

            File.SetAttributes(path, FileAttributes.Normal);
            File.Delete(path);
        }

        private void EnsureOwnedRootHasNoReparsePoint()
        {
            PathSafety.EnsureNoReparsePoints(paths.Root, paths.ProjectRoot);
        }
    }
}
