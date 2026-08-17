using System;
using System.IO;

namespace VRQuickTest
{
    internal static class PathSafety
    {
        public static bool IsInsideOwnedRoot(string candidatePath, string ownedRoot, bool allowRoot = false)
        {
            if (string.IsNullOrWhiteSpace(candidatePath) || string.IsNullOrWhiteSpace(ownedRoot))
            {
                return false;
            }

            try
            {
                var candidate = Normalize(candidatePath);
                var root = Normalize(ownedRoot);
                var comparison = IsCaseInsensitiveFileSystem()
                    ? StringComparison.OrdinalIgnoreCase
                    : StringComparison.Ordinal;

                if (string.Equals(candidate, root, comparison))
                {
                    return allowRoot;
                }

                return candidate.StartsWith(root + Path.DirectorySeparatorChar, comparison);
            }
            catch (Exception)
            {
                return false;
            }
        }

        public static string Normalize(string path)
        {
            return Path.GetFullPath(path)
                .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        }

        public static void EnsureNoReparsePoints(string candidatePath, string boundaryPath)
        {
            var boundary = Normalize(boundaryPath);
            var candidate = Normalize(candidatePath);
            if (!IsInsideOwnedRoot(candidate, boundary, true))
            {
                throw new InvalidOperationException("The VR QuickTest path does not resolve beneath the expected project root.");
            }

            var current = new DirectoryInfo(candidate);
            while (current != null && IsInsideOwnedRoot(current.FullName, boundary, true))
            {
                if (current.Exists && (current.Attributes & FileAttributes.ReparsePoint) != 0)
                {
                    throw new InvalidOperationException(
                        $"A symbolic link or reparse point is not allowed in the VR QuickTest-owned path: {current.FullName}");
                }

                if (string.Equals(Normalize(current.FullName), boundary,
                    IsCaseInsensitiveFileSystem() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal))
                {
                    return;
                }

                current = current.Parent;
            }

            throw new InvalidOperationException("The VR QuickTest path does not resolve beneath the expected project root.");
        }

        private static bool IsCaseInsensitiveFileSystem()
        {
            // Windows paths are case-insensitive by default. macOS can use a case-sensitive
            // APFS volume, so ordinal comparison is the conservative choice there.
            return Path.DirectorySeparatorChar == '\\';
        }
    }
}
