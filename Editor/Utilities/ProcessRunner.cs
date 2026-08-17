using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using UnityEditor;

namespace VRQuickTest
{
    internal sealed class ProcessResult
    {
        public int ExitCode;
        public string StandardOutput;
        public string StandardError;
        public bool WasCancelled;

        public bool Succeeded => ExitCode == 0 && !WasCancelled;
    }

    internal sealed class RunningProcess : IDisposable
    {
        private Process process;

        internal RunningProcess(Process process)
        {
            this.process = process;
        }

        public bool IsRunning
        {
            get
            {
                try
                {
                    return process != null && !process.HasExited;
                }
                catch (InvalidOperationException)
                {
                    return false;
                }
            }
        }

        public void Stop()
        {
            var ownedProcess = Interlocked.Exchange(ref process, null);
            if (ownedProcess == null)
            {
                return;
            }

            ProcessRunner.StopOwnedProcess(ownedProcess);
            ownedProcess.Dispose();
        }

        public void Dispose()
        {
            Stop();
        }
    }

    [InitializeOnLoad]
    internal sealed class ProcessRunner
    {
        private static readonly ConcurrentDictionary<int, Process> OwnedProcesses = new ConcurrentDictionary<int, Process>();

        static ProcessRunner()
        {
            AssemblyReloadEvents.beforeAssemblyReload += StopAllOwnedProcesses;
            EditorApplication.quitting += StopAllOwnedProcesses;
        }

        public async Task<ProcessResult> RunAsync(
            string executable,
            IReadOnlyList<string> arguments,
            CancellationToken cancellationToken,
            Action<string> onStandardOutput = null,
            Action<string> onStandardError = null)
        {
            ValidateExecutable(executable);
            var stdout = new StringBuilder();
            var stderr = new StringBuilder();
            var process = CreateProcess(executable, arguments, line =>
            {
                lock (stdout)
                {
                    stdout.AppendLine(line);
                }

                onStandardOutput?.Invoke(line);
            }, line =>
            {
                lock (stderr)
                {
                    stderr.AppendLine(line);
                }

                onStandardError?.Invoke(line);
            });

            var wasCancelled = false;
            try
            {
                StartOwnedProcess(process);
                using (cancellationToken.Register(() =>
                       {
                           wasCancelled = true;
                           StopOwnedProcess(process);
                       }))
                {
                    await Task.Run(() => process.WaitForExit()).ConfigureAwait(false);
                }

                // Required by Process when asynchronous output events are enabled.
                process.WaitForExit();
                return new ProcessResult
                {
                    ExitCode = wasCancelled ? -1 : process.ExitCode,
                    StandardOutput = stdout.ToString().TrimEnd(),
                    StandardError = stderr.ToString().TrimEnd(),
                    WasCancelled = wasCancelled
                };
            }
            finally
            {
                RemoveOwnedProcess(process);
                process.Dispose();
            }
        }

        public RunningProcess StartStreaming(
            string executable,
            IReadOnlyList<string> arguments,
            Action<string> onStandardOutput,
            Action<string> onStandardError)
        {
            ValidateExecutable(executable);
            var process = CreateProcess(executable, arguments, onStandardOutput, onStandardError);
            StartOwnedProcess(process);
            process.EnableRaisingEvents = true;
            process.Exited += (_, __) => RemoveOwnedProcess(process);
            return new RunningProcess(process);
        }

        internal static void StopOwnedProcess(Process process)
        {
            if (process == null)
            {
                return;
            }

            try
            {
                if (!process.HasExited)
                {
                    process.Kill();
                    process.WaitForExit(2000);
                }
            }
            catch (Exception)
            {
                // The child may have exited between HasExited and Kill.
            }
            finally
            {
                RemoveOwnedProcess(process);
            }
        }

        private static Process CreateProcess(
            string executable,
            IReadOnlyList<string> arguments,
            Action<string> onStandardOutput,
            Action<string> onStandardError)
        {
            var startInfo = new ProcessStartInfo
            {
                FileName = executable,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8
            };
            AddArguments(startInfo, arguments ?? Array.Empty<string>());

            var process = new Process { StartInfo = startInfo };
            process.OutputDataReceived += (_, eventArgs) =>
            {
                if (eventArgs.Data != null)
                {
                    onStandardOutput?.Invoke(eventArgs.Data);
                }
            };
            process.ErrorDataReceived += (_, eventArgs) =>
            {
                if (eventArgs.Data != null)
                {
                    onStandardError?.Invoke(eventArgs.Data);
                }
            };
            return process;
        }

        private static void AddArguments(ProcessStartInfo startInfo, IReadOnlyList<string> arguments)
        {
            // ArgumentList is available in newer Unity runtimes. Reflection keeps the package
            // compatible with Unity 2021's older Mono profile without falling back to a shell.
            var property = typeof(ProcessStartInfo).GetProperty("ArgumentList", BindingFlags.Instance | BindingFlags.Public);
            var list = property?.GetValue(startInfo, null) as System.Collections.IList;
            if (list != null)
            {
                foreach (var argument in arguments)
                {
                    list.Add(argument ?? string.Empty);
                }

                return;
            }

            startInfo.Arguments = string.Join(" ", arguments.Select(QuoteProcessArgument));
        }

        internal static string QuoteProcessArgument(string argument)
        {
            if (string.IsNullOrEmpty(argument))
            {
                return "\"\"";
            }

            if (!argument.Any(char.IsWhiteSpace) && argument.IndexOfAny(new[] { '\"', '\\' }) < 0)
            {
                return argument;
            }

            var result = new StringBuilder("\"");
            var backslashes = 0;
            foreach (var character in argument)
            {
                if (character == '\\')
                {
                    backslashes++;
                    continue;
                }

                if (character == '\"')
                {
                    result.Append('\\', backslashes * 2 + 1);
                    result.Append('\"');
                    backslashes = 0;
                    continue;
                }

                result.Append('\\', backslashes);
                backslashes = 0;
                result.Append(character);
            }

            result.Append('\\', backslashes * 2);
            result.Append('\"');
            return result.ToString();
        }

        private static void StartOwnedProcess(Process process)
        {
            if (!process.Start())
            {
                throw new InvalidOperationException($"Could not start process: {process.StartInfo.FileName}");
            }

            OwnedProcesses.TryAdd(process.Id, process);
            process.BeginOutputReadLine();
            process.BeginErrorReadLine();
        }

        private static void RemoveOwnedProcess(Process process)
        {
            try
            {
                if (process != null)
                {
                    OwnedProcesses.TryRemove(process.Id, out _);
                }
            }
            catch (InvalidOperationException)
            {
                // A process that never started has no ID.
            }
        }

        private static void StopAllOwnedProcesses()
        {
            foreach (var process in OwnedProcesses.Values.ToArray())
            {
                StopOwnedProcess(process);
            }
        }

        private static void ValidateExecutable(string executable)
        {
            if (string.IsNullOrWhiteSpace(executable))
            {
                throw new ArgumentException("Executable path cannot be empty.", nameof(executable));
            }
        }
    }
}
