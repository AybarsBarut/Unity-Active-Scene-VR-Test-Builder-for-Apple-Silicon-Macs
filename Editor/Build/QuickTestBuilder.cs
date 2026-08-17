using System;
using System.IO;
using System.Threading;
using UnityEditor;
using UnityEditor.Build.Reporting;

namespace VRQuickTest
{
    internal sealed class QuickTestBuildResult
    {
        public bool Succeeded;
        public string ApkPath;
        public string ApplicationId;
        public TimeSpan Duration;
        public ulong TotalSize;
        public int Warnings;
        public int Errors;
        public BuildResult UnityResult;
        public bool Reused;
    }

    internal sealed class QuickTestBuilder
    {
        private readonly QuickTestPaths paths;
        private readonly QuickTestLogger logger;

        public QuickTestBuilder(QuickTestPaths paths, QuickTestLogger logger)
        {
            this.paths = paths;
            this.logger = logger;
        }

        public bool CanReuse(string scenePath, string applicationId, QuickTestConfiguration configuration)
        {
            if (!configuration.ReuseLastBuild || !File.Exists(paths.Apk))
            {
                return false;
            }

            try
            {
                var current = BuildFingerprint.Create(scenePath, applicationId, configuration, paths);
                return current.Matches(BuildFingerprint.TryLoad(paths));
            }
            catch (Exception exception)
            {
                logger.Warning("The build fingerprint could not be verified; rebuilding for correctness. " + exception.Message);
                return false;
            }
        }

        public QuickTestBuildResult Build(string scenePath, QuickTestConfiguration configuration, CancellationToken cancellationToken)
        {
            if (cancellationToken.IsCancellationRequested)
            {
                throw new OperationCanceledException(cancellationToken);
            }

            if (string.IsNullOrWhiteSpace(scenePath) || !scenePath.StartsWith("Assets/", StringComparison.Ordinal) || !File.Exists(Path.Combine(paths.ProjectRoot, scenePath)))
            {
                throw new InvalidOperationException("The active scene has no valid saved path under Assets.");
            }

            paths.EnsureDirectories();
            if (configuration.ScriptDebugging && !configuration.DevelopmentBuild)
            {
                throw new InvalidOperationException("Script Debugging requires Development Build to be enabled.");
            }

            using (var snapshot = BuildConfigurationSnapshot.Capture())
            {
                var applicationId = snapshot.ApplyApplicationId(configuration);
                var buildOptions = BuildOptions.None;
                if (configuration.DevelopmentBuild)
                {
                    buildOptions |= BuildOptions.Development;
                }

                if (configuration.ScriptDebugging)
                {
                    buildOptions |= BuildOptions.AllowDebugging;
                }

                if (configuration.AutoConnectProfiler)
                {
                    buildOptions |= BuildOptions.ConnectWithProfiler;
                }

                logger.Info($"Starting single-scene Android build: {scenePath}");
                var report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
                {
                    scenes = new[] { scenePath },
                    locationPathName = paths.Apk,
                    target = BuildTarget.Android,
                    targetGroup = BuildTargetGroup.Android,
                    options = buildOptions
                });

                var summary = report.summary;
                var result = new QuickTestBuildResult
                {
                    Succeeded = summary.result == BuildResult.Succeeded && File.Exists(paths.Apk),
                    ApkPath = paths.Apk,
                    ApplicationId = applicationId,
                    Duration = summary.totalTime,
                    TotalSize = summary.totalSize,
                    Warnings = summary.totalWarnings,
                    Errors = summary.totalErrors,
                    UnityResult = summary.result
                };

                if (!result.Succeeded)
                {
                    throw new InvalidOperationException(
                        $"Android build {summary.result}. Unity reported {summary.totalErrors} error(s) and {summary.totalWarnings} warning(s). Check the Console and {paths.BuildLog}.");
                }

                BuildFingerprint.Create(scenePath, applicationId, configuration, paths).Save(paths);
                logger.Info($"Build completed in {result.Duration.TotalSeconds:0.0}s ({FormatBytes(result.TotalSize)}). Application ID: {applicationId}");
                return result;
            }
        }

        public QuickTestBuildResult CreateReusedResult(string applicationId)
        {
            var info = new FileInfo(paths.Apk);
            logger.Info("Reusing the last APK because its verified build fingerprint matches.");
            return new QuickTestBuildResult
            {
                Succeeded = true,
                ApkPath = paths.Apk,
                ApplicationId = applicationId,
                TotalSize = (ulong)info.Length,
                Reused = true,
                UnityResult = BuildResult.Succeeded
            };
        }

        private static string FormatBytes(ulong value)
        {
            const double megabyte = 1024d * 1024d;
            return value >= megabyte ? $"{value / megabyte:0.0} MB" : $"{value / 1024d:0.0} KB";
        }
    }
}
