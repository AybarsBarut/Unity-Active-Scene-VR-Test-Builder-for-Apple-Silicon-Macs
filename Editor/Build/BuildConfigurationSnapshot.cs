using System;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEditor.Build;

namespace VRQuickTest
{
    internal sealed class RestorableSetting<T> : IDisposable
    {
        private readonly T originalValue;
        private readonly Action<T> setter;
        private bool restored;

        public RestorableSetting(Func<T> getter, Action<T> setter)
        {
            this.setter = setter ?? throw new ArgumentNullException(nameof(setter));
            originalValue = (getter ?? throw new ArgumentNullException(nameof(getter)))();
        }

        public T OriginalValue => originalValue;

        public void SetTemporary(T value)
        {
            if (restored)
            {
                throw new ObjectDisposedException(nameof(RestorableSetting<T>));
            }

            setter(value);
        }

        public void Restore()
        {
            if (restored)
            {
                return;
            }

            setter(originalValue);
            restored = true;
        }

        public void Dispose()
        {
            Restore();
        }
    }

    internal sealed class BuildConfigurationSnapshot : IDisposable
    {
        private static readonly Regex ValidSuffix = new Regex("^(\\.[A-Za-z][A-Za-z0-9_]*)+$", RegexOptions.CultureInvariant);
        private readonly RestorableSetting<string> applicationId;

        private BuildConfigurationSnapshot()
        {
            applicationId = new RestorableSetting<string>(
                () => PlayerSettings.GetApplicationIdentifier(NamedBuildTarget.Android),
                value => PlayerSettings.SetApplicationIdentifier(NamedBuildTarget.Android, value));
        }

        public string OriginalApplicationId => applicationId.OriginalValue;
        public string EffectiveApplicationId { get; private set; }

        public static BuildConfigurationSnapshot Capture()
        {
            return new BuildConfigurationSnapshot();
        }

        public static string CalculateEffectiveApplicationId(QuickTestConfiguration configuration)
        {
            var original = PlayerSettings.GetApplicationIdentifier(NamedBuildTarget.Android);
            if (!configuration.UseDedicatedApplicationId)
            {
                return original;
            }

            var suffix = string.IsNullOrWhiteSpace(configuration.ApplicationIdSuffix)
                ? ".quicktest"
                : configuration.ApplicationIdSuffix.Trim();
            ValidateSuffix(suffix);
            return original + suffix;
        }

        public string ApplyApplicationId(QuickTestConfiguration configuration)
        {
            var effective = OriginalApplicationId;
            if (configuration.UseDedicatedApplicationId)
            {
                var suffix = string.IsNullOrWhiteSpace(configuration.ApplicationIdSuffix)
                    ? ".quicktest"
                    : configuration.ApplicationIdSuffix.Trim();
                ValidateSuffix(suffix);

                effective += suffix;
                applicationId.SetTemporary(effective);
            }

            EffectiveApplicationId = effective;
            return effective;
        }

        private static void ValidateSuffix(string suffix)
        {
            if (!ValidSuffix.IsMatch(suffix))
            {
                throw new InvalidOperationException(
                    "QuickTest application ID suffix is invalid. Use dot-separated identifier segments such as '.quicktest'.");
            }
        }

        public void Dispose()
        {
            applicationId.Dispose();
        }
    }
}
