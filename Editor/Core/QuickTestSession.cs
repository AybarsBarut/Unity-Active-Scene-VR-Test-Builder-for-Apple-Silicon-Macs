using System;
using System.IO;
using UnityEngine;

namespace VRQuickTest
{
    [Serializable]
    internal sealed class QuickTestSession
    {
        public string SessionId;
        public string StartedUtc;
        public string UpdatedUtc;
        public string ScenePath;
        public string ApkPath;
        public string ApplicationId;
        public string DeviceSerial;
        public string State;
        public bool BuildSucceeded;
        public bool InstallSucceeded;
        public bool EndedCleanly;

        public static QuickTestSession Create(string scenePath)
        {
            var now = DateTime.UtcNow.ToString("O");
            return new QuickTestSession
            {
                SessionId = Guid.NewGuid().ToString("N"),
                StartedUtc = now,
                UpdatedUtc = now,
                ScenePath = scenePath,
                State = QuickTestState.Idle.ToString()
            };
        }

        public void Save(QuickTestPaths paths)
        {
            paths.EnsureDirectories();
            UpdatedUtc = DateTime.UtcNow.ToString("O");
            var tempPath = paths.SessionFile + ".tmp";
            File.WriteAllText(tempPath, JsonUtility.ToJson(this, true));
            if (File.Exists(paths.SessionFile))
            {
                File.Delete(paths.SessionFile);
            }

            File.Move(tempPath, paths.SessionFile);
        }

        public static QuickTestSession TryLoad(QuickTestPaths paths)
        {
            try
            {
                return File.Exists(paths.SessionFile)
                    ? JsonUtility.FromJson<QuickTestSession>(File.ReadAllText(paths.SessionFile))
                    : null;
            }
            catch (Exception)
            {
                return null;
            }
        }
    }
}
