using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using UnityEditor;

namespace VRQuickTest
{
    internal sealed class ADBService
    {
        private static readonly Regex SafeSerial = new Regex("^[A-Za-z0-9._:-]+$", RegexOptions.CultureInvariant);
        private static readonly Regex SafeApplicationId = new Regex("^[A-Za-z][A-Za-z0-9_]*(\\.[A-Za-z][A-Za-z0-9_]*)+$", RegexOptions.CultureInvariant);
        private readonly ProcessRunner processRunner;
        private readonly QuickTestLogger logger;
        private string cachedAdbPath;

        public ADBService(ProcessRunner processRunner, QuickTestLogger logger)
        {
            this.processRunner = processRunner ?? throw new ArgumentNullException(nameof(processRunner));
            this.logger = logger;
        }

        public string ResolveAdbPath(string overridePath)
        {
            if (!string.IsNullOrWhiteSpace(overridePath))
            {
                var fullOverride = Path.GetFullPath(overridePath);
                if (!File.Exists(fullOverride))
                {
                    throw new FileNotFoundException("The configured ADB override does not exist.", fullOverride);
                }

                return fullOverride;
            }

            if (!string.IsNullOrWhiteSpace(cachedAdbPath) && File.Exists(cachedAdbPath))
            {
                return cachedAdbPath;
            }

            var executableName = Environment.OSVersion.Platform == PlatformID.Win32NT ? "adb.exe" : "adb";
            var candidates = new List<string>();
            AddSdkCandidate(candidates, TryGetUnityAndroidSdkRoot(), executableName);
            AddSdkCandidate(candidates, Environment.GetEnvironmentVariable("ANDROID_SDK_ROOT"), executableName);
            AddSdkCandidate(candidates, Environment.GetEnvironmentVariable("ANDROID_HOME"), executableName);
            AddSdkCandidate(candidates, Path.Combine(EditorApplication.applicationContentsPath, "PlaybackEngines", "AndroidPlayer", "SDK"), executableName);

            var pathValue = Environment.GetEnvironmentVariable("PATH") ?? string.Empty;
            foreach (var directory in pathValue.Split(Path.PathSeparator))
            {
                if (!string.IsNullOrWhiteSpace(directory))
                {
                    candidates.Add(Path.Combine(directory.Trim(), executableName));
                }
            }

            cachedAdbPath = candidates.FirstOrDefault(File.Exists);
            if (string.IsNullOrWhiteSpace(cachedAdbPath))
            {
                throw new FileNotFoundException(
                    "ADB was not found. Install Android Build Support (including SDK & NDK Tools) for this Unity Editor in Unity Hub, or set an ADB override in VR QuickTest.");
            }

            return cachedAdbPath;
        }

        public async Task<IReadOnlyList<ADBDevice>> GetDevicesAsync(string overridePath, CancellationToken cancellationToken)
        {
            var result = await RunAsync(overridePath, new[] { "devices", "-l" }, cancellationToken);
            EnsureSuccess(result, "ADB could not enumerate devices.");
            return ADBDevice.ParseDevicesOutput(result.StandardOutput);
        }

        public async Task InstallApkAsync(string overridePath, string serial, string apkPath, CancellationToken cancellationToken)
        {
            ValidateSerial(serial);
            if (!File.Exists(apkPath))
            {
                throw new FileNotFoundException("The QuickTest APK does not exist. Build the active scene first.", apkPath);
            }

            logger?.Info($"Installing {Path.GetFileName(apkPath)} on {serial}...");
            var result = await RunForDeviceAsync(overridePath, serial, new[] { "install", "-r", apkPath }, cancellationToken);
            if (!result.Succeeded || result.StandardOutput.IndexOf("Success", StringComparison.OrdinalIgnoreCase) < 0)
            {
                throw CreateCommandException("APK installation failed.", result);
            }
        }

        public async Task<string> LaunchApplicationAsync(string overridePath, string serial, string applicationId, CancellationToken cancellationToken)
        {
            ValidateApplicationId(applicationId);
            var resolveResult = await RunForDeviceAsync(
                overridePath,
                serial,
                new[] { "shell", "cmd", "package", "resolve-activity", "--brief", applicationId },
                cancellationToken);

            var component = ExtractResolvedActivity(resolveResult.StandardOutput, applicationId);
            ProcessResult launchResult;
            if (!string.IsNullOrWhiteSpace(component))
            {
                launchResult = await RunForDeviceAsync(
                    overridePath,
                    serial,
                    new[] { "shell", "am", "start", "-n", component },
                    cancellationToken);
            }
            else
            {
                logger?.Warning("Android launcher activity could not be resolved explicitly; using the package launcher intent fallback.");
                launchResult = await RunForDeviceAsync(
                    overridePath,
                    serial,
                    new[] { "shell", "monkey", "-p", applicationId, "-c", "android.intent.category.LAUNCHER", "1" },
                    cancellationToken);
            }

            EnsureSuccess(launchResult, $"Android could not launch {applicationId}.");
            return component;
        }

        public async Task StopApplicationAsync(string overridePath, string serial, string applicationId, CancellationToken cancellationToken)
        {
            ValidateApplicationId(applicationId);
            var result = await RunForDeviceAsync(
                overridePath,
                serial,
                new[] { "shell", "am", "force-stop", applicationId },
                cancellationToken);
            EnsureSuccess(result, $"Android could not stop {applicationId}.");
        }

        public async Task UninstallApplicationAsync(string overridePath, string serial, string applicationId, CancellationToken cancellationToken)
        {
            ValidateApplicationId(applicationId);
            var result = await RunForDeviceAsync(overridePath, serial, new[] { "uninstall", applicationId }, cancellationToken);
            if (!result.Succeeded && result.StandardOutput.IndexOf("Unknown package", StringComparison.OrdinalIgnoreCase) < 0)
            {
                throw CreateCommandException($"Android could not uninstall {applicationId}.", result);
            }
        }

        public async Task ClearLogcatAsync(string overridePath, string serial, CancellationToken cancellationToken)
        {
            var result = await RunForDeviceAsync(overridePath, serial, new[] { "logcat", "-c" }, cancellationToken);
            EnsureSuccess(result, "Android logcat could not be cleared.");
        }

        public async Task<string> TryGetProcessIdAsync(string overridePath, string serial, string applicationId, CancellationToken cancellationToken)
        {
            ValidateApplicationId(applicationId);
            var result = await RunForDeviceAsync(
                overridePath,
                serial,
                new[] { "shell", "pidof", applicationId },
                cancellationToken);
            if (!result.Succeeded)
            {
                return string.Empty;
            }

            var first = (result.StandardOutput ?? string.Empty)
                .Split((char[])null, StringSplitOptions.RemoveEmptyEntries)
                .FirstOrDefault();
            return first != null && first.All(char.IsDigit) ? first : string.Empty;
        }

        internal static string ExtractResolvedActivity(string output, string applicationId)
        {
            if (string.IsNullOrWhiteSpace(output))
            {
                return string.Empty;
            }

            var lines = output.Replace("\r", string.Empty).Split('\n');
            for (var index = lines.Length - 1; index >= 0; index--)
            {
                var candidate = lines[index].Trim();
                if (candidate.StartsWith(applicationId + "/", StringComparison.Ordinal) && candidate.IndexOf(' ') < 0)
                {
                    return candidate;
                }
            }

            return string.Empty;
        }

        private Task<ProcessResult> RunForDeviceAsync(
            string overridePath,
            string serial,
            IReadOnlyList<string> command,
            CancellationToken cancellationToken)
        {
            ValidateSerial(serial);
            var arguments = new List<string> { "-s", serial };
            arguments.AddRange(command);
            return RunAsync(overridePath, arguments, cancellationToken);
        }

        private Task<ProcessResult> RunAsync(string overridePath, IReadOnlyList<string> arguments, CancellationToken cancellationToken)
        {
            return processRunner.RunAsync(ResolveAdbPath(overridePath), arguments, cancellationToken);
        }

        private static void EnsureSuccess(ProcessResult result, string message)
        {
            if (!result.Succeeded)
            {
                throw CreateCommandException(message, result);
            }
        }

        private static InvalidOperationException CreateCommandException(string message, ProcessResult result)
        {
            var details = string.IsNullOrWhiteSpace(result.StandardError) ? result.StandardOutput : result.StandardError;
            return new InvalidOperationException($"{message}\n{details}".TrimEnd());
        }

        private static void ValidateSerial(string serial)
        {
            if (string.IsNullOrWhiteSpace(serial) || !SafeSerial.IsMatch(serial))
            {
                throw new ArgumentException("ADB device serial is empty or contains unsupported characters.", nameof(serial));
            }
        }

        private static void ValidateApplicationId(string applicationId)
        {
            if (string.IsNullOrWhiteSpace(applicationId) || !SafeApplicationId.IsMatch(applicationId))
            {
                throw new ArgumentException("Android application ID is invalid.", nameof(applicationId));
            }
        }

        private static void AddSdkCandidate(ICollection<string> candidates, string sdkRoot, string executableName)
        {
            if (!string.IsNullOrWhiteSpace(sdkRoot))
            {
                candidates.Add(Path.Combine(sdkRoot, "platform-tools", executableName));
            }
        }

        private static string TryGetUnityAndroidSdkRoot()
        {
            try
            {
                foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
                {
                    var type = assembly.GetType("UnityEditor.Android.AndroidExternalToolsSettings", false);
                    var property = type?.GetProperty("sdkRootPath", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
                    var value = property?.GetValue(null, null) as string;
                    if (!string.IsNullOrWhiteSpace(value))
                    {
                        return value;
                    }
                }
            }
            catch (Exception)
            {
                // Fall through to environment and Editor installation paths.
            }

            return string.Empty;
        }
    }
}
