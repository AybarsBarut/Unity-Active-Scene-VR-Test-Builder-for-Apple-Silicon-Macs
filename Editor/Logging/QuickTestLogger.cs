using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace VRQuickTest
{
    internal enum QuickTestLogLevel
    {
        Info,
        Warning,
        Error,
        Device
    }

    internal readonly struct QuickTestLogEntry
    {
        public QuickTestLogEntry(DateTime timestamp, QuickTestLogLevel level, string message)
        {
            Timestamp = timestamp;
            Level = level;
            Message = message;
        }

        public DateTime Timestamp { get; }
        public QuickTestLogLevel Level { get; }
        public string Message { get; }

        public override string ToString()
        {
            var marker = Level == QuickTestLogLevel.Error ? "x" : Level == QuickTestLogLevel.Warning ? "!" : "+";
            return $"[{Timestamp:HH:mm:ss}] [{marker}] {Message}";
        }
    }

    internal sealed class QuickTestLogger
    {
        private const int MaxEntries = 5000;
        private readonly object gate = new object();
        private readonly List<QuickTestLogEntry> entries = new List<QuickTestLogEntry>();
        private readonly ConcurrentQueue<QuickTestLogEntry> pendingFileWrites = new ConcurrentQueue<QuickTestLogEntry>();
        private readonly QuickTestPaths paths;

        public QuickTestLogger(QuickTestPaths paths)
        {
            this.paths = paths;
        }

        public event Action EntryAdded;

        public IReadOnlyList<QuickTestLogEntry> Snapshot()
        {
            lock (gate)
            {
                return entries.ToArray();
            }
        }

        public void Info(string message) => Add(QuickTestLogLevel.Info, message);
        public void Warning(string message) => Add(QuickTestLogLevel.Warning, message);
        public void Error(string message) => Add(QuickTestLogLevel.Error, message);
        public void Device(string message) => Add(QuickTestLogLevel.Device, message);

        public void ClearMemory()
        {
            lock (gate)
            {
                entries.Clear();
            }

            EntryAdded?.Invoke();
        }

        public void DiscardPendingFileWrites()
        {
            while (pendingFileWrites.TryDequeue(out _))
            {
            }
        }

        public string ToText()
        {
            var builder = new StringBuilder();
            foreach (var entry in Snapshot())
            {
                builder.AppendLine(entry.ToString());
            }

            return builder.ToString();
        }

        public void FlushToDisk()
        {
            if (pendingFileWrites.IsEmpty)
            {
                return;
            }

            var drained = new List<QuickTestLogEntry>();
            var build = new StringBuilder();
            var device = new StringBuilder();
            while (pendingFileWrites.TryDequeue(out var entry))
            {
                drained.Add(entry);
                var target = entry.Level == QuickTestLogLevel.Device ? device : build;
                target.AppendLine(entry.ToString());
            }

            try
            {
                paths.EnsureDirectories();
                if (build.Length > 0)
                {
                    File.AppendAllText(paths.BuildLog, build.ToString());
                }

                if (device.Length > 0)
                {
                    File.AppendAllText(paths.DeviceLog, device.ToString());
                }
            }
            catch (Exception)
            {
                // Keep the in-memory panel usable and retry disk persistence on a later update.
                foreach (var entry in drained)
                {
                    pendingFileWrites.Enqueue(entry);
                }
            }
        }

        private void Add(QuickTestLogLevel level, string message)
        {
            if (string.IsNullOrWhiteSpace(message))
            {
                return;
            }

            var entry = new QuickTestLogEntry(DateTime.Now, level, message.TrimEnd());
            lock (gate)
            {
                entries.Add(entry);
                if (entries.Count > MaxEntries)
                {
                    entries.RemoveRange(0, entries.Count - MaxEntries);
                }
            }

            pendingFileWrites.Enqueue(entry);
            EntryAdded?.Invoke();
        }
    }
}
