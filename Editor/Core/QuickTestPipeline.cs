using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace VRQuickTest
{
    internal sealed class QuickTestPipeline : IDisposable
    {
        private readonly QuickTestPaths paths;
        private readonly QuickTestLogger logger;
        private readonly QuickTestValidator validator;
        private readonly QuickTestBuilder builder;
        private readonly ADBService adb;
        private readonly LogcatService logcat;
        private readonly QuickTestCleanupService cleanup;
        private readonly Dictionary<string, TimeSpan> stageDurations = new Dictionary<string, TimeSpan>();
        private CancellationTokenSource cancellation;

        public QuickTestPipeline(
            QuickTestPaths paths,
            QuickTestLogger logger,
            QuickTestValidator validator,
            QuickTestBuilder builder,
            ADBService adb,
            LogcatService logcat,
            QuickTestCleanupService cleanup)
        {
            this.paths = paths;
            this.logger = logger;
            this.validator = validator;
            this.builder = builder;
            this.adb = adb;
            this.logcat = logcat;
            this.cleanup = cleanup;
            State = new QuickTestStateMachine();
            State.Changed += _ => Updated?.Invoke();
            Session = QuickTestSession.TryLoad(paths);
        }

        public QuickTestStateMachine State { get; }
        public QuickTestSession Session { get; private set; }
        public QuickTestBuildResult LastBuildResult { get; private set; }
        public string LastError { get; private set; }
        public IReadOnlyDictionary<string, TimeSpan> StageDurations => stageDurations;

        public event Action Updated;

        public async Task QuickTestAsync(QuickTestConfiguration configuration, ADBDevice selectedDevice)
        {
            if (!BeginOperation())
            {
                return;
            }

            var total = Stopwatch.StartNew();
            try
            {
                State.TransitionTo(QuickTestState.Validating);
                var validation = await MeasureAsync("Validation", () => Task.FromResult(validator.ValidateAndPrepareActiveScene()));
                var device = await MeasureAsync("Device", () => ValidateDeviceAsync(configuration, selectedDevice, cancellation.Token));
                var applicationId = BuildConfigurationSnapshot.CalculateEffectiveApplicationId(configuration);
                Session = QuickTestSession.Create(validation.ScenePath);
                Session.ApplicationId = applicationId;
                Session.DeviceSerial = device.Serial;
                SaveSession();

                if (builder.CanReuse(validation.ScenePath, applicationId, configuration))
                {
                    LastBuildResult = builder.CreateReusedResult(applicationId);
                }
                else
                {
                    State.TransitionTo(QuickTestState.Building);
                    LastBuildResult = await MeasureAsync(
                        "Build",
                        () => Task.FromResult(builder.Build(validation.ScenePath, configuration, cancellation.Token)));
                    Session.BuildSucceeded = true;
                    Session.ApkPath = LastBuildResult.ApkPath;
                    SaveSession();
                }

                Session.BuildSucceeded = true;
                Session.ApkPath = paths.Apk;
                SaveSession();

                if (!configuration.AutoInstall)
                {
                    State.TransitionTo(QuickTestState.Idle);
                    logger.Info("Build is ready. Automatic installation is disabled.");
                    SaveSession();
                    return;
                }

                State.TransitionTo(QuickTestState.Installing);
                await MeasureAsync("Install", () => adb.InstallApkAsync(configuration.AdbPathOverride, device.Serial, paths.Apk, cancellation.Token));
                Session.InstallSucceeded = true;
                SaveSession();

                if (configuration.CleanupMode == QuickTestCleanupMode.AfterSuccessfulInstallation)
                {
                    cleanup.CleanLastBuild();
                }

                if (!configuration.AutoLaunch)
                {
                    State.TransitionTo(QuickTestState.Idle);
                    logger.Info("Installation succeeded. Automatic launch is disabled.");
                    SaveSession();
                    return;
                }

                await LaunchCoreAsync(configuration, device.Serial, applicationId);
            }
            catch (OperationCanceledException exception)
            {
                logger.Warning(string.IsNullOrWhiteSpace(exception.Message) ? "QuickTest was cancelled." : exception.Message);
                TransitionToIdleSafely();
                SaveSession();
            }
            catch (Exception exception)
            {
                Fail(exception);
            }
            finally
            {
                total.Stop();
                stageDurations["Total"] = total.Elapsed;
                EndOperation();
            }
        }

        public async Task BuildOnlyAsync(QuickTestConfiguration configuration)
        {
            if (!BeginOperation())
            {
                return;
            }

            try
            {
                State.TransitionTo(QuickTestState.Validating);
                var validation = await MeasureAsync("Validation", () => Task.FromResult(validator.ValidateAndPrepareActiveScene()));
                var applicationId = BuildConfigurationSnapshot.CalculateEffectiveApplicationId(configuration);
                Session = QuickTestSession.Create(validation.ScenePath);
                Session.ApplicationId = applicationId;
                State.TransitionTo(QuickTestState.Building);
                LastBuildResult = await MeasureAsync(
                    "Build",
                    () => Task.FromResult(builder.Build(validation.ScenePath, configuration, cancellation.Token)));
                Session.BuildSucceeded = true;
                Session.ApkPath = LastBuildResult.ApkPath;
                State.TransitionTo(QuickTestState.Idle);
                SaveSession();
            }
            catch (OperationCanceledException exception)
            {
                logger.Warning(exception.Message);
                TransitionToIdleSafely();
            }
            catch (Exception exception)
            {
                Fail(exception);
            }
            finally
            {
                EndOperation();
            }
        }

        public async Task InstallLastBuildAsync(QuickTestConfiguration configuration, ADBDevice selectedDevice)
        {
            if (!BeginOperation())
            {
                return;
            }

            try
            {
                State.TransitionTo(QuickTestState.Validating);
                if (!File.Exists(paths.Apk))
                {
                    throw new FileNotFoundException("No QuickTest APK is available. Use Build Only or Quick Test Active Scene first.", paths.Apk);
                }

                var device = await ValidateDeviceAsync(configuration, selectedDevice, cancellation.Token);
                State.TransitionTo(QuickTestState.Installing);
                await MeasureAsync("Install", () => adb.InstallApkAsync(configuration.AdbPathOverride, device.Serial, paths.Apk, cancellation.Token));
                EnsureSessionForExistingBuild(configuration, device.Serial);
                Session.InstallSucceeded = true;
                State.TransitionTo(QuickTestState.Idle);
                SaveSession();
                logger.Info("APK installation succeeded.");
            }
            catch (OperationCanceledException)
            {
                TransitionToIdleSafely();
            }
            catch (Exception exception)
            {
                Fail(exception);
            }
            finally
            {
                EndOperation();
            }
        }

        public async Task LaunchAsync(QuickTestConfiguration configuration, ADBDevice selectedDevice)
        {
            if (!BeginOperation())
            {
                return;
            }

            try
            {
                State.TransitionTo(QuickTestState.Validating);
                var device = await ValidateDeviceAsync(configuration, selectedDevice, cancellation.Token);
                EnsureSessionForExistingBuild(configuration, device.Serial);
                await LaunchCoreAsync(configuration, device.Serial, Session.ApplicationId);
            }
            catch (OperationCanceledException)
            {
                TransitionToIdleSafely();
            }
            catch (Exception exception)
            {
                Fail(exception);
            }
            finally
            {
                EndOperation();
            }
        }

        public async Task StopAsync(QuickTestConfiguration configuration, ADBDevice selectedDevice)
        {
            if (!BeginOperation(true))
            {
                return;
            }

            try
            {
                logcat.Stop();
                State.TransitionTo(QuickTestState.Stopping);
                var serial = Session?.DeviceSerial;
                if (string.IsNullOrWhiteSpace(serial))
                {
                    serial = selectedDevice?.Serial;
                }

                var applicationId = Session?.ApplicationId;
                if (string.IsNullOrWhiteSpace(applicationId))
                {
                    applicationId = BuildConfigurationSnapshot.CalculateEffectiveApplicationId(configuration);
                }

                if (!string.IsNullOrWhiteSpace(serial))
                {
                    await adb.StopApplicationAsync(configuration.AdbPathOverride, serial, applicationId, cancellation.Token);
                    logger.Info("QuickTest application stopped.");
                    if (configuration.UninstallAfterTest)
                    {
                        await adb.UninstallApplicationAsync(configuration.AdbPathOverride, serial, applicationId, cancellation.Token);
                        logger.Info("QuickTest application uninstalled.");
                    }
                }

                var cleaned = false;
                if (configuration.CleanupMode == QuickTestCleanupMode.WhenTestSessionEnds)
                {
                    State.TransitionTo(QuickTestState.Cleaning);
                    cleanup.CleanAllArtifacts();
                    logger.ClearMemory();
                    logger.DiscardPendingFileWrites();
                    cleaned = true;
                }

                if (Session != null)
                {
                    Session.EndedCleanly = true;
                }

                State.TransitionTo(QuickTestState.Idle);
                if (!cleaned)
                {
                    SaveSession();
                }
            }
            catch (OperationCanceledException)
            {
                TransitionToIdleSafely();
            }
            catch (Exception exception)
            {
                Fail(exception);
            }
            finally
            {
                EndOperation();
            }
        }

        public Task CleanLastBuildAsync()
        {
            return RunCleanupAsync(cleanup.CleanLastBuild, false);
        }

        public Task CleanAllArtifactsAsync()
        {
            return RunCleanupAsync(cleanup.CleanAllArtifacts, true);
        }

        public void Cancel()
        {
            if (cancellation != null && !cancellation.IsCancellationRequested)
            {
                logger.Warning("Cancellation requested. Unity's BuildPlayer call cannot be interrupted safely; external ADB operations will stop immediately.");
                cancellation.Cancel();
            }
        }

        public void Dispose()
        {
            Cancel();
            logcat.Dispose();
            cancellation?.Dispose();
        }

        private async Task LaunchCoreAsync(QuickTestConfiguration configuration, string serial, string applicationId)
        {
            if (configuration.ClearLogcatBeforeLaunch)
            {
                await adb.ClearLogcatAsync(configuration.AdbPathOverride, serial, cancellation.Token);
            }

            State.TransitionTo(QuickTestState.Launching);
            await MeasureAsync("Launch", () => adb.LaunchApplicationAsync(configuration.AdbPathOverride, serial, applicationId, cancellation.Token));
            if (configuration.StreamLogcat)
            {
                await logcat.StartAsync(configuration.AdbPathOverride, serial, applicationId, cancellation.Token);
            }

            State.TransitionTo(QuickTestState.Running);
            logger.Info("QuickTest application is running.");
            SaveSession();
        }

        private async Task<ADBDevice> ValidateDeviceAsync(
            QuickTestConfiguration configuration,
            ADBDevice selectedDevice,
            CancellationToken cancellationToken)
        {
            if (selectedDevice == null || string.IsNullOrWhiteSpace(selectedDevice.Serial))
            {
                throw new InvalidOperationException("No Android device is selected. Connect a Quest, enable USB debugging, then refresh devices.");
            }

            var devices = await adb.GetDevicesAsync(configuration.AdbPathOverride, cancellationToken);
            var current = devices.FirstOrDefault(device => string.Equals(device.Serial, selectedDevice.Serial, StringComparison.Ordinal));
            if (current == null)
            {
                throw new InvalidOperationException($"Device {selectedDevice.Serial} is no longer connected. Reconnect it and refresh devices.");
            }

            if (current.State == ADBDeviceState.Unauthorized)
            {
                throw new InvalidOperationException(
                    "ADB device detected but unauthorized. Put on the headset, approve the USB debugging request, and select 'Always allow from this computer'.");
            }

            if (current.State == ADBDeviceState.Offline)
            {
                throw new InvalidOperationException("The selected ADB device is offline. Reconnect USB, wake the headset, and refresh devices.");
            }

            if (!current.IsReady)
            {
                throw new InvalidOperationException($"The selected device is not ready (state: {current.State}).");
            }

            logger.Info("Ready device: " + current.DisplayName);
            return current;
        }

        private async Task RunCleanupAsync(Action operation, bool clearLogState)
        {
            if (!BeginOperation(true))
            {
                return;
            }

            try
            {
                logcat.Stop();
                logger.FlushToDisk();
                State.TransitionTo(QuickTestState.Cleaning);
                await Task.Run(operation);
                if (clearLogState)
                {
                    logger.ClearMemory();
                    logger.DiscardPendingFileWrites();
                }
                Session = null;
                State.TransitionTo(QuickTestState.Idle);
            }
            catch (Exception exception)
            {
                Fail(exception);
            }
            finally
            {
                EndOperation();
            }
        }

        private bool BeginOperation(bool allowRunning = false)
        {
            if (State.IsBusy || (!allowRunning && State.Current == QuickTestState.Running))
            {
                logger.Warning($"Cannot start another operation while VR QuickTest is {State.Current}.");
                return false;
            }

            if (State.Current == QuickTestState.Failed)
            {
                State.Reset();
            }

            cancellation?.Dispose();
            cancellation = new CancellationTokenSource();
            LastError = string.Empty;
            stageDurations.Clear();
            return true;
        }

        private void EndOperation()
        {
            logger.FlushToDisk();
            cancellation?.Dispose();
            cancellation = null;
            Updated?.Invoke();
        }

        private void Fail(Exception exception)
        {
            LastError = exception.Message;
            logger.Error(exception.Message);
            try
            {
                State.TransitionTo(QuickTestState.Failed);
            }
            catch (InvalidOperationException)
            {
                State.Reset();
                State.TransitionTo(QuickTestState.Failed);
            }

            SaveSession();
        }

        private void TransitionToIdleSafely()
        {
            if (State.CanTransitionTo(QuickTestState.Idle))
            {
                State.TransitionTo(QuickTestState.Idle);
            }
            else
            {
                State.Reset();
            }
        }

        private void EnsureSessionForExistingBuild(QuickTestConfiguration configuration, string serial)
        {
            if (Session == null)
            {
                Session = QuickTestSession.Create(string.Empty);
            }

            Session.ApkPath = paths.Apk;
            if (string.IsNullOrWhiteSpace(Session.ApplicationId))
            {
                Session.ApplicationId = BuildConfigurationSnapshot.CalculateEffectiveApplicationId(configuration);
            }
            Session.DeviceSerial = serial;
        }

        private void SaveSession()
        {
            if (Session == null)
            {
                return;
            }

            try
            {
                Session.State = State.Current.ToString();
                Session.Save(paths);
            }
            catch (Exception exception)
            {
                logger.Error("QuickTest session state could not be persisted: " + exception.Message);
            }
        }

        private async Task MeasureAsync(string name, Func<Task> action)
        {
            var stopwatch = Stopwatch.StartNew();
            try
            {
                await action();
            }
            finally
            {
                stopwatch.Stop();
                stageDurations[name] = stopwatch.Elapsed;
                Updated?.Invoke();
            }
        }

        private async Task<T> MeasureAsync<T>(string name, Func<Task<T>> action)
        {
            var stopwatch = Stopwatch.StartNew();
            try
            {
                return await action();
            }
            finally
            {
                stopwatch.Stop();
                stageDurations[name] = stopwatch.Elapsed;
                Updated?.Invoke();
            }
        }
    }
}
