using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace VRQuickTest
{
    internal sealed class LogcatService : IDisposable
    {
        private readonly ProcessRunner processRunner;
        private readonly ADBService adbService;
        private readonly QuickTestLogger logger;
        private RunningProcess runningProcess;

        public LogcatService(ProcessRunner processRunner, ADBService adbService, QuickTestLogger logger)
        {
            this.processRunner = processRunner;
            this.adbService = adbService;
            this.logger = logger;
        }

        public bool IsPaused { get; set; }
        public bool IsRunning => runningProcess != null && runningProcess.IsRunning;

        public async Task StartAsync(string adbOverride, string serial, string applicationId, CancellationToken cancellationToken)
        {
            Stop();
            var arguments = new List<string> { "-s", serial, "logcat", "-v", "threadtime" };
            var processId = await adbService.TryGetProcessIdAsync(adbOverride, serial, applicationId, cancellationToken);
            if (!string.IsNullOrWhiteSpace(processId))
            {
                arguments.Add("--pid=" + processId);
                logger.Info($"Streaming logcat for {applicationId} (PID {processId}).");
            }
            else
            {
                arguments.AddRange(new[] { "Unity:I", "AndroidRuntime:E", "*:S" });
                logger.Warning("The app PID was not available; logcat is filtered to Unity and AndroidRuntime tags.");
            }

            var adbPath = adbService.ResolveAdbPath(adbOverride);
            runningProcess = processRunner.StartStreaming(
                adbPath,
                arguments,
                line =>
                {
                    if (!IsPaused)
                    {
                        logger.Device(line);
                    }
                },
                line =>
                {
                    if (!IsPaused)
                    {
                        logger.Device("logcat: " + line);
                    }
                });
        }

        public void Stop()
        {
            var process = runningProcess;
            runningProcess = null;
            process?.Dispose();
        }

        public void Dispose()
        {
            Stop();
        }
    }
}
