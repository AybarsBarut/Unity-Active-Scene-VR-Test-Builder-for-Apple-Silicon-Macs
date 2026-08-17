using System;
using System.IO;
using UnityEngine;

namespace VRQuickTest
{
    internal sealed class QuickTestPaths
    {
        public QuickTestPaths(string projectRoot)
        {
            if (string.IsNullOrWhiteSpace(projectRoot))
            {
                throw new ArgumentException("Project root cannot be empty.", nameof(projectRoot));
            }

            ProjectRoot = Path.GetFullPath(projectRoot);
            Root = Path.GetFullPath(Path.Combine(ProjectRoot, "Temp", "VRQuickTest"));
            Builds = Path.Combine(Root, "Builds");
            Logs = Path.Combine(Root, "Logs");
            State = Path.Combine(Root, "State");
            Cache = Path.Combine(Root, "Cache");
            Apk = Path.Combine(Builds, "ActiveScene.apk");
            BuildLog = Path.Combine(Logs, "build.log");
            DeviceLog = Path.Combine(Logs, "device.log");
            SessionFile = Path.Combine(State, "session.json");
            FingerprintFile = Path.Combine(State, "fingerprint.json");
        }

        public string ProjectRoot { get; }
        public string Root { get; }
        public string Builds { get; }
        public string Logs { get; }
        public string State { get; }
        public string Cache { get; }
        public string Apk { get; }
        public string BuildLog { get; }
        public string DeviceLog { get; }
        public string SessionFile { get; }
        public string FingerprintFile { get; }

        public static QuickTestPaths ForCurrentProject()
        {
            return new QuickTestPaths(Path.GetDirectoryName(Application.dataPath));
        }

        public void EnsureDirectories()
        {
            PathSafety.EnsureNoReparsePoints(Root, ProjectRoot);
            Directory.CreateDirectory(Builds);
            Directory.CreateDirectory(Logs);
            Directory.CreateDirectory(State);
            Directory.CreateDirectory(Cache);
            PathSafety.EnsureNoReparsePoints(Root, ProjectRoot);
        }
    }
}
