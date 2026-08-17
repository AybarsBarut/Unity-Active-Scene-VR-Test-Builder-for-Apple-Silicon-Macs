using NUnit.Framework;

namespace VRQuickTest.Tests
{
    internal sealed class ADBParsingTests
    {
        [Test]
        public void ParsesReadyUnauthorizedAndOfflineDevices()
        {
            const string output =
                "List of devices attached\n" +
                "2G0ABC123 device product:hollywood model:Quest_3 device:hollywood transport_id:1\n" +
                "QUEST-PENDING unauthorized usb:1-2 transport_id:2\n" +
                "emulator-5554 offline transport_id:3\n";

            var devices = ADBDevice.ParseDevicesOutput(output);

            Assert.That(devices.Count, Is.EqualTo(3));
            Assert.That(devices[0].Serial, Is.EqualTo("2G0ABC123"));
            Assert.That(devices[0].State, Is.EqualTo(ADBDeviceState.Device));
            Assert.That(devices[0].Model, Is.EqualTo("Quest_3"));
            Assert.That(devices[1].State, Is.EqualTo(ADBDeviceState.Unauthorized));
            Assert.That(devices[2].State, Is.EqualTo(ADBDeviceState.Offline));
        }

        [Test]
        public void IgnoresDaemonAndMalformedLines()
        {
            const string output = "* daemon started successfully *\nList of devices attached\nmalformed\n";
            Assert.That(ADBDevice.ParseDevicesOutput(output), Is.Empty);
        }

        [Test]
        public void ExtractsResolvedLauncherActivity()
        {
            var component = ADBService.ExtractResolvedActivity(
                "priority=0\ncom.company.app/com.unity3d.player.UnityPlayerActivity\n",
                "com.company.app");
            Assert.That(component, Is.EqualTo("com.company.app/com.unity3d.player.UnityPlayerActivity"));
        }

        [Test]
        public void DoesNotAcceptActivityFromAnotherPackage()
        {
            var component = ADBService.ExtractResolvedActivity(
                "com.other.app/com.unity3d.player.UnityPlayerActivity\n",
                "com.company.app");
            Assert.That(component, Is.Empty);
        }
    }
}
