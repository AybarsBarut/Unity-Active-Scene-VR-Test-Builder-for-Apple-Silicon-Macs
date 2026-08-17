using System;
using System.Collections.Generic;

namespace VRQuickTest
{
    internal enum ADBDeviceState
    {
        Device,
        Offline,
        Unauthorized,
        Unknown
    }

    [Serializable]
    internal sealed class ADBDevice
    {
        public string Serial;
        public ADBDeviceState State;
        public string Model;
        public string Product;
        public string DeviceName;
        public string TransportId;

        public bool IsReady => State == ADBDeviceState.Device;

        public string DisplayName
        {
            get
            {
                var model = string.IsNullOrWhiteSpace(Model) ? "Android device" : Model.Replace('_', ' ');
                return $"{model} — {Serial} ({State.ToString().ToLowerInvariant()})";
            }
        }

        public static IReadOnlyList<ADBDevice> ParseDevicesOutput(string output)
        {
            var devices = new List<ADBDevice>();
            if (string.IsNullOrWhiteSpace(output))
            {
                return devices;
            }

            var lines = output.Replace("\r", string.Empty).Split('\n');
            foreach (var rawLine in lines)
            {
                var line = rawLine.Trim();
                if (line.Length == 0 || line.StartsWith("List of devices", StringComparison.OrdinalIgnoreCase) || line.StartsWith("* daemon", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                var fields = line.Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
                if (fields.Length < 2)
                {
                    continue;
                }

                var device = new ADBDevice
                {
                    Serial = fields[0],
                    State = ParseState(fields[1])
                };

                for (var index = 2; index < fields.Length; index++)
                {
                    var separator = fields[index].IndexOf(':');
                    if (separator <= 0)
                    {
                        continue;
                    }

                    var key = fields[index].Substring(0, separator);
                    var value = fields[index].Substring(separator + 1);
                    switch (key)
                    {
                        case "model": device.Model = value; break;
                        case "product": device.Product = value; break;
                        case "device": device.DeviceName = value; break;
                        case "transport_id": device.TransportId = value; break;
                    }
                }

                devices.Add(device);
            }

            return devices;
        }

        private static ADBDeviceState ParseState(string state)
        {
            switch (state?.ToLowerInvariant())
            {
                case "device": return ADBDeviceState.Device;
                case "offline": return ADBDeviceState.Offline;
                case "unauthorized": return ADBDeviceState.Unauthorized;
                default: return ADBDeviceState.Unknown;
            }
        }
    }
}
