using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace VRQuickTest
{
    internal sealed class VRQuickTestWindow : EditorWindow
    {
        private QuickTestPaths paths;
        private QuickTestConfiguration configuration;
        private QuickTestLogger logger;
        private ProcessRunner processRunner;
        private ADBService adb;
        private LogcatService logcat;
        private QuickTestPipeline pipeline;
        private IReadOnlyList<ADBDevice> devices = Array.Empty<ADBDevice>();
        private CancellationTokenSource deviceRefreshCancellation;
        private Vector2 mainScroll;
        private Vector2 logScroll;
        private bool showSettings = true;
        private bool showLogs = true;
        private bool refreshingDevices;
        private volatile bool repaintRequested;
        private string deviceRefreshError;
        private GUIStyle statusStyle;
        private GUIStyle logStyle;

        [MenuItem("Tools/VR QuickTest", priority = 1200)]
        private static void Open()
        {
            var window = GetWindow<VRQuickTestWindow>();
            window.titleContent = new GUIContent("VR QuickTest");
            window.minSize = new Vector2(520f, 560f);
            window.Show();
        }

        private void OnEnable()
        {
            paths = QuickTestPaths.ForCurrentProject();
            configuration = QuickTestConfiguration.Load();
            logger = new QuickTestLogger(paths);
            logger.EntryAdded += RequestRepaint;
            processRunner = new ProcessRunner();
            adb = new ADBService(processRunner, logger);
            logcat = new LogcatService(processRunner, adb, logger);
            var cleanup = new QuickTestCleanupService(paths, logger);
            pipeline = new QuickTestPipeline(
                paths,
                logger,
                new QuickTestValidator(logger),
                new QuickTestBuilder(paths, logger),
                adb,
                logcat,
                cleanup);
            pipeline.Updated += RequestRepaint;
            _ = RefreshDevicesAsync();
        }

        private void OnDisable()
        {
            configuration?.Save();
            deviceRefreshCancellation?.Cancel();
            deviceRefreshCancellation?.Dispose();
            deviceRefreshCancellation = null;
            pipeline?.Dispose();
            if (logger != null)
            {
                logger.EntryAdded -= RequestRepaint;
                logger.FlushToDisk();
            }
        }

        private void Update()
        {
            logger?.FlushToDisk();
            if (repaintRequested)
            {
                repaintRequested = false;
                Repaint();
            }
        }

        private void OnGUI()
        {
            EnsureStyles();
            mainScroll = EditorGUILayout.BeginScrollView(mainScroll);
            DrawHeader();
            DrawStaleSessionNotice();
            DrawSceneAndDevice();
            EditorGUILayout.Space(8f);
            DrawPrimaryActions();
            EditorGUILayout.Space(8f);
            DrawSettings();
            EditorGUILayout.Space(8f);
            DrawStatus();
            EditorGUILayout.Space(8f);
            DrawLogs();
            EditorGUILayout.EndScrollView();
        }

        private void DrawHeader()
        {
            EditorGUILayout.LabelField("VR QuickTest", EditorStyles.largeLabel);
            EditorGUILayout.LabelField(
                "Build and deploy only the active scene to an Android VR headset.",
                EditorStyles.wordWrappedMiniLabel);
            EditorGUILayout.Space(4f);
        }

        private void DrawStaleSessionNotice()
        {
            var session = pipeline?.Session;
            var isStale = session != null && !session.EndedCleanly &&
                          !string.Equals(session.State, QuickTestState.Idle.ToString(), StringComparison.Ordinal) &&
                          Directory.Exists(paths.Root);
            if (!isStale)
            {
                return;
            }

            EditorGUILayout.HelpBox(
                $"Previous QuickTest artifacts were detected (last state: {session.State}). They were kept for crash recovery.",
                MessageType.Warning);
            EditorGUILayout.BeginHorizontal();
            if (GUILayout.Button("Clean"))
            {
                RunOperation(() => pipeline.CleanAllArtifactsAsync());
            }

            if (GUILayout.Button("Keep"))
            {
                session.EndedCleanly = true;
                session.Save(paths);
                Repaint();
            }
            EditorGUILayout.EndHorizontal();
        }

        private void DrawSceneAndDevice()
        {
            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                var activeScene = SceneManager.GetActiveScene();
                EditorGUILayout.LabelField("Active Scene", EditorStyles.boldLabel);
                EditorGUILayout.SelectableLabel(
                    string.IsNullOrWhiteSpace(activeScene.path) ? "<Unsaved scene>" : activeScene.path,
                    EditorStyles.textField,
                    GUILayout.Height(EditorGUIUtility.singleLineHeight));
                EditorGUILayout.LabelField("Target", "Android / Quest (OpenXR)");

                EditorGUILayout.Space(4f);
                EditorGUILayout.BeginHorizontal();
                EditorGUILayout.LabelField("Device", GUILayout.Width(EditorGUIUtility.labelWidth - 4f));
                DrawDevicePopup();
                using (new EditorGUI.DisabledScope(refreshingDevices || pipeline.State.IsBusy))
                {
                    if (GUILayout.Button(refreshingDevices ? "Refreshing..." : "Refresh", GUILayout.Width(92f)))
                    {
                        _ = RefreshDevicesAsync();
                    }
                }
                EditorGUILayout.EndHorizontal();

                var selected = SelectedDevice;
                if (selected != null && selected.State == ADBDeviceState.Unauthorized)
                {
                    EditorGUILayout.HelpBox(
                        "ADB device detected but unauthorized. Put on the headset and approve USB debugging; choose 'Always allow from this computer'.",
                        MessageType.Warning);
                }
                else if (!string.IsNullOrWhiteSpace(deviceRefreshError))
                {
                    EditorGUILayout.HelpBox(deviceRefreshError, MessageType.Warning);
                }
            }
        }

        private void DrawDevicePopup()
        {
            if (devices.Count == 0)
            {
                EditorGUILayout.LabelField(refreshingDevices ? "Searching..." : "No ADB devices", EditorStyles.miniLabel);
                return;
            }

            var labels = devices.Select(device => device.DisplayName).ToArray();
            var currentIndex = Math.Max(0, devices.ToList().FindIndex(device => device.Serial == configuration.SelectedDeviceSerial));
            var nextIndex = EditorGUILayout.Popup(currentIndex, labels);
            if (nextIndex >= 0 && nextIndex < devices.Count && configuration.SelectedDeviceSerial != devices[nextIndex].Serial)
            {
                configuration.SelectedDeviceSerial = devices[nextIndex].Serial;
                configuration.Save();
            }
        }

        private void DrawPrimaryActions()
        {
            var state = pipeline.State;
            using (new EditorGUI.DisabledScope(state.IsBusy || state.Current == QuickTestState.Running))
            {
                if (GUILayout.Button("Quick Test Active Scene", GUILayout.Height(34f)))
                {
                    RunOperation(() => pipeline.QuickTestAsync(configuration, SelectedDevice));
                }

                EditorGUILayout.BeginHorizontal();
                if (GUILayout.Button("Build Only"))
                {
                    RunOperation(() => pipeline.BuildOnlyAsync(configuration));
                }

                if (GUILayout.Button("Install Last Build"))
                {
                    RunOperation(() => pipeline.InstallLastBuildAsync(configuration, SelectedDevice));
                }

                if (GUILayout.Button("Launch"))
                {
                    RunOperation(() => pipeline.LaunchAsync(configuration, SelectedDevice));
                }
                EditorGUILayout.EndHorizontal();
            }

            EditorGUILayout.BeginHorizontal();
            using (new EditorGUI.DisabledScope(state.IsBusy && state.Current != QuickTestState.Running))
            {
                if (GUILayout.Button("Stop"))
                {
                    RunOperation(() => pipeline.StopAsync(configuration, SelectedDevice));
                }
            }

            using (new EditorGUI.DisabledScope(!state.IsBusy))
            {
                if (GUILayout.Button("Cancel"))
                {
                    pipeline.Cancel();
                }
            }
            EditorGUILayout.EndHorizontal();
        }

        private void DrawSettings()
        {
            showSettings = EditorGUILayout.Foldout(showSettings, "Settings", true);
            if (!showSettings)
            {
                return;
            }

            EditorGUI.BeginChangeCheck();
            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                configuration.DevelopmentBuild = EditorGUILayout.Toggle("Development Build", configuration.DevelopmentBuild);
                using (new EditorGUI.DisabledScope(!configuration.DevelopmentBuild))
                {
                    configuration.ScriptDebugging = EditorGUILayout.Toggle("Script Debugging", configuration.ScriptDebugging);
                    configuration.AutoConnectProfiler = EditorGUILayout.Toggle("Autoconnect Profiler", configuration.AutoConnectProfiler);
                }
                configuration.AutoInstall = EditorGUILayout.Toggle("Auto Install", configuration.AutoInstall);
                configuration.AutoLaunch = EditorGUILayout.Toggle("Auto Launch", configuration.AutoLaunch);
                configuration.StreamLogcat = EditorGUILayout.Toggle("Stream Logcat", configuration.StreamLogcat);
                configuration.ClearLogcatBeforeLaunch = EditorGUILayout.Toggle("Clear Logcat Before Launch", configuration.ClearLogcatBeforeLaunch);
                configuration.ReuseLastBuild = EditorGUILayout.Toggle("Reuse Verified Build", configuration.ReuseLastBuild);
                configuration.UseDedicatedApplicationId = EditorGUILayout.Toggle("Dedicated Application ID", configuration.UseDedicatedApplicationId);
                using (new EditorGUI.DisabledScope(!configuration.UseDedicatedApplicationId))
                {
                    configuration.ApplicationIdSuffix = EditorGUILayout.TextField("Application ID Suffix", configuration.ApplicationIdSuffix);
                }
                configuration.UninstallAfterTest = EditorGUILayout.Toggle("Uninstall After Stop", configuration.UninstallAfterTest);
                configuration.CleanupMode = (QuickTestCleanupMode)EditorGUILayout.EnumPopup("Cleanup Mode", configuration.CleanupMode);
                configuration.AdbPathOverride = EditorGUILayout.TextField("ADB Override", configuration.AdbPathOverride);

                EditorGUILayout.Space(3f);
                EditorGUILayout.BeginHorizontal();
                using (new EditorGUI.DisabledScope(pipeline.State.IsBusy))
                {
                    if (GUILayout.Button("Clean Last Build"))
                    {
                        RunOperation(() => pipeline.CleanLastBuildAsync());
                    }

                    if (GUILayout.Button("Clean All QuickTest Artifacts"))
                    {
                        if (EditorUtility.DisplayDialog(
                                "Clean VR QuickTest Artifacts",
                                "Delete only the files owned by VR QuickTest under Temp/VRQuickTest?",
                                "Clean",
                                "Cancel"))
                        {
                            RunOperation(() => pipeline.CleanAllArtifactsAsync());
                        }
                    }
                }
                EditorGUILayout.EndHorizontal();
            }

            if (EditorGUI.EndChangeCheck())
            {
                if (!configuration.DevelopmentBuild)
                {
                    configuration.ScriptDebugging = false;
                    configuration.AutoConnectProfiler = false;
                }
                configuration.Save();
            }
        }

        private void DrawStatus()
        {
            EditorGUILayout.LabelField("Status", EditorStyles.boldLabel);
            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                EditorGUILayout.LabelField("State", pipeline.State.Current.ToString(), statusStyle);
                if (pipeline.LastBuildResult != null)
                {
                    var build = pipeline.LastBuildResult;
                    EditorGUILayout.LabelField("Build", build.Reused ? "Reused verified APK" : build.UnityResult.ToString());
                    EditorGUILayout.LabelField("APK", build.ApkPath ?? paths.Apk);
                    EditorGUILayout.LabelField("Size", FormatBytes(build.TotalSize));
                    EditorGUILayout.LabelField("Warnings / Errors", $"{build.Warnings} / {build.Errors}");
                }

                foreach (var stage in pipeline.StageDurations)
                {
                    EditorGUILayout.LabelField(stage.Key, FormatDuration(stage.Value));
                }

                if (!string.IsNullOrWhiteSpace(pipeline.LastError))
                {
                    EditorGUILayout.HelpBox(pipeline.LastError, MessageType.Error);
                }
            }
        }

        private void DrawLogs()
        {
            showLogs = EditorGUILayout.Foldout(showLogs, "Logs", true);
            if (!showLogs)
            {
                return;
            }

            EditorGUILayout.BeginHorizontal();
            if (GUILayout.Button(logcat.IsPaused ? "Resume" : "Pause", GUILayout.Width(72f)))
            {
                logcat.IsPaused = !logcat.IsPaused;
            }
            if (GUILayout.Button("Clear", GUILayout.Width(72f)))
            {
                logger.ClearMemory();
            }
            if (GUILayout.Button("Copy", GUILayout.Width(72f)))
            {
                EditorGUIUtility.systemCopyBuffer = logger.ToText();
            }
            if (GUILayout.Button("Save", GUILayout.Width(72f)))
            {
                SaveVisibleLog();
            }
            GUILayout.FlexibleSpace();
            EditorGUILayout.EndHorizontal();

            logScroll = EditorGUILayout.BeginScrollView(logScroll, EditorStyles.helpBox, GUILayout.MinHeight(180f), GUILayout.MaxHeight(360f));
            EditorGUILayout.SelectableLabel(logger.ToText(), logStyle, GUILayout.ExpandHeight(true));
            EditorGUILayout.EndScrollView();
        }

        private async Task RefreshDevicesAsync()
        {
            if (refreshingDevices || adb == null)
            {
                return;
            }

            refreshingDevices = true;
            deviceRefreshError = string.Empty;
            deviceRefreshCancellation?.Cancel();
            deviceRefreshCancellation?.Dispose();
            deviceRefreshCancellation = new CancellationTokenSource();
            try
            {
                devices = await adb.GetDevicesAsync(configuration.AdbPathOverride, deviceRefreshCancellation.Token);
                if (devices.Count > 0 && devices.All(device => device.Serial != configuration.SelectedDeviceSerial))
                {
                    var preferred = devices.FirstOrDefault(device => device.IsReady) ?? devices[0];
                    configuration.SelectedDeviceSerial = preferred.Serial;
                    configuration.Save();
                }
            }
            catch (OperationCanceledException)
            {
                // Window refresh was superseded or the window is closing.
            }
            catch (Exception exception)
            {
                devices = Array.Empty<ADBDevice>();
                deviceRefreshError = exception.Message;
            }
            finally
            {
                refreshingDevices = false;
                RequestRepaint();
            }
        }

        private ADBDevice SelectedDevice =>
            devices.FirstOrDefault(device => device.Serial == configuration.SelectedDeviceSerial);

        private async void RunOperation(Func<Task> operation)
        {
            try
            {
                await operation();
            }
            catch (Exception exception)
            {
                // Pipeline operations normally convert failures into state. This guards UI-only failures.
                logger.Error(exception.Message);
            }
            finally
            {
                Repaint();
            }
        }

        private void SaveVisibleLog()
        {
            var savePath = EditorUtility.SaveFilePanel("Save VR QuickTest Log", string.Empty, "VRQuickTest.log", "log");
            if (!string.IsNullOrWhiteSpace(savePath))
            {
                File.WriteAllText(savePath, logger.ToText());
            }
        }

        private void RequestRepaint()
        {
            repaintRequested = true;
        }

        private void EnsureStyles()
        {
            statusStyle = statusStyle ?? new GUIStyle(EditorStyles.label) { fontStyle = FontStyle.Bold };
            logStyle = logStyle ?? new GUIStyle(EditorStyles.textArea)
            {
                wordWrap = false,
                richText = false,
                stretchHeight = true
            };
        }

        private static string FormatDuration(TimeSpan duration)
        {
            return duration.TotalMinutes >= 1d
                ? $"{(int)duration.TotalMinutes:00}:{duration.Seconds:00}.{duration.Milliseconds / 100}"
                : $"{duration.TotalSeconds:0.0} s";
        }

        private static string FormatBytes(ulong value)
        {
            return value >= 1024UL * 1024UL
                ? $"{value / (1024d * 1024d):0.0} MB"
                : $"{value / 1024d:0.0} KB";
        }
    }
}
