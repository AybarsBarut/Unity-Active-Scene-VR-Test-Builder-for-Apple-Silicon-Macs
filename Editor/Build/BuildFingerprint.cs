using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using UnityEditor;
using UnityEditor.Build;
using UnityEngine;

namespace VRQuickTest
{
    [Serializable]
    internal sealed class BuildFingerprint
    {
        public string Hash;
        public string ScenePath;
        public string CreatedUtc;

        public static BuildFingerprint Create(string scenePath, string applicationId, QuickTestConfiguration configuration, QuickTestPaths paths)
        {
            var inputs = new List<string>
            {
                "schema=2",
                "unity=" + Application.unityVersion,
                "scene=" + scenePath,
                "sceneDependencyHash=" + AssetDatabase.GetAssetDependencyHash(scenePath),
                "target=Android",
                "backend=" + PlayerSettings.GetScriptingBackend(NamedBuildTarget.Android),
                "architectures=" + PlayerSettings.Android.targetArchitectures,
                "graphics=" + string.Join(",", PlayerSettings.GetGraphicsAPIs(BuildTarget.Android).Select(value => value.ToString())),
                "applicationId=" + applicationId,
                "development=" + configuration.DevelopmentBuild,
                "debugging=" + configuration.ScriptDebugging,
                "profiler=" + configuration.AutoConnectProfiler
            };

            AppendFileStamp(inputs, Path.Combine(paths.ProjectRoot, "ProjectSettings", "ProjectSettings.asset"));
            AppendFileStamp(inputs, Path.Combine(paths.ProjectRoot, "ProjectSettings", "XRPackageSettings.asset"));
            AppendFileStamp(inputs, Path.Combine(paths.ProjectRoot, "Packages", "manifest.json"));
            AppendFileStamp(inputs, Path.Combine(paths.ProjectRoot, "Packages", "packages-lock.json"));

            foreach (var assetPath in FindGlobalBuildInputs())
            {
                var absolute = Path.Combine(paths.ProjectRoot, assetPath.Replace('/', Path.DirectorySeparatorChar));
                AppendFileStamp(inputs, absolute);
            }

            inputs.Sort(StringComparer.Ordinal);
            return new BuildFingerprint
            {
                Hash = ComputeHash(string.Join("\n", inputs)),
                ScenePath = scenePath,
                CreatedUtc = DateTime.UtcNow.ToString("O")
            };
        }

        public bool Matches(BuildFingerprint other)
        {
            return other != null &&
                   string.Equals(Hash, other.Hash, StringComparison.Ordinal) &&
                   string.Equals(ScenePath, other.ScenePath, StringComparison.Ordinal);
        }

        public void Save(QuickTestPaths paths)
        {
            paths.EnsureDirectories();
            File.WriteAllText(paths.FingerprintFile, JsonUtility.ToJson(this, true));
        }

        public static BuildFingerprint TryLoad(QuickTestPaths paths)
        {
            try
            {
                return File.Exists(paths.FingerprintFile)
                    ? JsonUtility.FromJson<BuildFingerprint>(File.ReadAllText(paths.FingerprintFile))
                    : null;
            }
            catch (Exception)
            {
                return null;
            }
        }

        private static IEnumerable<string> FindGlobalBuildInputs()
        {
            var guids = AssetDatabase.FindAssets(string.Empty, new[] { "Assets" });
            var inputs = new HashSet<string>(StringComparer.Ordinal);
            foreach (var guid in guids)
            {
                var path = AssetDatabase.GUIDToAssetPath(guid);
                var extension = Path.GetExtension(path).ToLowerInvariant();
                if (extension == ".cs" || extension == ".asmdef" || extension == ".asmref" || extension == ".rsp" ||
                    path.IndexOf("/Resources/", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    path.IndexOf("/StreamingAssets/", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    inputs.Add(path);
                }
            }

            return inputs.OrderBy(value => value, StringComparer.Ordinal);
        }

        private static void AppendFileStamp(ICollection<string> inputs, string absolutePath)
        {
            if (!File.Exists(absolutePath))
            {
                inputs.Add(absolutePath + "=<missing>");
                return;
            }

            var info = new FileInfo(absolutePath);
            inputs.Add($"{absolutePath}={info.Length}:{info.LastWriteTimeUtc.Ticks}");
        }

        private static string ComputeHash(string value)
        {
            using (var sha = SHA256.Create())
            {
                return string.Concat(sha.ComputeHash(Encoding.UTF8.GetBytes(value)).Select(valueByte => valueByte.ToString("x2")));
            }
        }
    }
}
