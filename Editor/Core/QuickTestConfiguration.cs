using System;
using UnityEditor;

namespace VRQuickTest
{
    internal enum QuickTestCleanupMode
    {
        Explicit,
        AfterSuccessfulInstallation,
        WhenTestSessionEnds
    }

    [Serializable]
    internal sealed class QuickTestConfiguration
    {
        private const string Prefix = "VRQuickTest.";

        public bool DevelopmentBuild = true;
        public bool ScriptDebugging;
        public bool AutoConnectProfiler;
        public bool AutoInstall = true;
        public bool AutoLaunch = true;
        public bool StreamLogcat = true;
        public bool ClearLogcatBeforeLaunch = true;
        public bool UninstallAfterTest;
        public bool UseDedicatedApplicationId = true;
        public bool ReuseLastBuild = true;
        public string ApplicationIdSuffix = ".quicktest";
        public string SelectedDeviceSerial = string.Empty;
        public string AdbPathOverride = string.Empty;
        public QuickTestCleanupMode CleanupMode = QuickTestCleanupMode.Explicit;

        public static QuickTestConfiguration Load()
        {
            return new QuickTestConfiguration
            {
                DevelopmentBuild = EditorPrefs.GetBool(Prefix + nameof(DevelopmentBuild), true),
                ScriptDebugging = EditorPrefs.GetBool(Prefix + nameof(ScriptDebugging), false),
                AutoConnectProfiler = EditorPrefs.GetBool(Prefix + nameof(AutoConnectProfiler), false),
                AutoInstall = EditorPrefs.GetBool(Prefix + nameof(AutoInstall), true),
                AutoLaunch = EditorPrefs.GetBool(Prefix + nameof(AutoLaunch), true),
                StreamLogcat = EditorPrefs.GetBool(Prefix + nameof(StreamLogcat), true),
                ClearLogcatBeforeLaunch = EditorPrefs.GetBool(Prefix + nameof(ClearLogcatBeforeLaunch), true),
                UninstallAfterTest = EditorPrefs.GetBool(Prefix + nameof(UninstallAfterTest), false),
                UseDedicatedApplicationId = EditorPrefs.GetBool(Prefix + nameof(UseDedicatedApplicationId), true),
                ReuseLastBuild = EditorPrefs.GetBool(Prefix + nameof(ReuseLastBuild), true),
                ApplicationIdSuffix = EditorPrefs.GetString(Prefix + nameof(ApplicationIdSuffix), ".quicktest"),
                SelectedDeviceSerial = EditorPrefs.GetString(Prefix + nameof(SelectedDeviceSerial), string.Empty),
                AdbPathOverride = EditorPrefs.GetString(Prefix + nameof(AdbPathOverride), string.Empty),
                CleanupMode = (QuickTestCleanupMode)EditorPrefs.GetInt(Prefix + nameof(CleanupMode), (int)QuickTestCleanupMode.Explicit)
            };
        }

        public void Save()
        {
            EditorPrefs.SetBool(Prefix + nameof(DevelopmentBuild), DevelopmentBuild);
            EditorPrefs.SetBool(Prefix + nameof(ScriptDebugging), ScriptDebugging);
            EditorPrefs.SetBool(Prefix + nameof(AutoConnectProfiler), AutoConnectProfiler);
            EditorPrefs.SetBool(Prefix + nameof(AutoInstall), AutoInstall);
            EditorPrefs.SetBool(Prefix + nameof(AutoLaunch), AutoLaunch);
            EditorPrefs.SetBool(Prefix + nameof(StreamLogcat), StreamLogcat);
            EditorPrefs.SetBool(Prefix + nameof(ClearLogcatBeforeLaunch), ClearLogcatBeforeLaunch);
            EditorPrefs.SetBool(Prefix + nameof(UninstallAfterTest), UninstallAfterTest);
            EditorPrefs.SetBool(Prefix + nameof(UseDedicatedApplicationId), UseDedicatedApplicationId);
            EditorPrefs.SetBool(Prefix + nameof(ReuseLastBuild), ReuseLastBuild);
            EditorPrefs.SetString(Prefix + nameof(ApplicationIdSuffix), ApplicationIdSuffix ?? string.Empty);
            EditorPrefs.SetString(Prefix + nameof(SelectedDeviceSerial), SelectedDeviceSerial ?? string.Empty);
            EditorPrefs.SetString(Prefix + nameof(AdbPathOverride), AdbPathOverride ?? string.Empty);
            EditorPrefs.SetInt(Prefix + nameof(CleanupMode), (int)CleanupMode);
        }
    }
}
