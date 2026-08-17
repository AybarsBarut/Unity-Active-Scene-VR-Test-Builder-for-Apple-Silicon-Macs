using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace VRQuickTest
{
    internal sealed class QuickTestValidationResult
    {
        public string ScenePath;
        public readonly List<string> Warnings = new List<string>();
    }

    internal sealed class QuickTestValidator
    {
        private readonly QuickTestLogger logger;

        public QuickTestValidator(QuickTestLogger logger)
        {
            this.logger = logger;
        }

        public QuickTestValidationResult ValidateAndPrepareActiveScene()
        {
            if (EditorApplication.isCompiling)
            {
                throw new InvalidOperationException("Unity is compiling scripts. Wait for compilation to finish before starting VR QuickTest.");
            }

            if (EditorApplication.isUpdating)
            {
                throw new InvalidOperationException("Unity is importing or updating assets. Wait for the operation to finish before starting VR QuickTest.");
            }

            if (EditorUtility.scriptCompilationFailed)
            {
                throw new InvalidOperationException("The project has script compilation errors. Resolve the Console errors before building VR QuickTest.");
            }

            if (!BuildPipeline.IsBuildTargetSupported(BuildTargetGroup.Android, BuildTarget.Android))
            {
                throw new InvalidOperationException(
                    $"Android Build Support is not installed for Unity {Application.unityVersion}. Install it from Unity Hub > Installs > {Application.unityVersion} > Add modules, including SDK & NDK Tools and OpenJDK.");
            }

            if (EditorUserBuildSettings.activeBuildTarget != BuildTarget.Android)
            {
                throw new InvalidOperationException(
                    "Android is not the active build target. Switch to Android in File > Build Settings (or Build Profiles), wait for asset reimport to finish, then run VR QuickTest again.");
            }

            var scene = SceneManager.GetActiveScene();
            if (!scene.IsValid() || !scene.isLoaded)
            {
                throw new InvalidOperationException("There is no valid loaded active scene to build.");
            }

            if (scene.isDirty || string.IsNullOrWhiteSpace(scene.path))
            {
                logger.Info("The active scene has unsaved changes; requesting an explicit save decision.");
                if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
                {
                    throw new OperationCanceledException("The scene save prompt was cancelled. No build was started.");
                }

                scene = SceneManager.GetActiveScene();
            }

            if (scene.isDirty)
            {
                throw new InvalidOperationException("The active scene is still dirty. Save it before starting VR QuickTest.");
            }

            if (string.IsNullOrWhiteSpace(scene.path) || !scene.path.StartsWith("Assets/", StringComparison.Ordinal) || !AssetDatabase.LoadAssetAtPath<SceneAsset>(scene.path))
            {
                throw new InvalidOperationException("The active scene must be saved as a .unity asset under this project's Assets folder.");
            }

            var result = new QuickTestValidationResult { ScenePath = scene.path };
            ValidateAndroidSettings(result.Warnings);
            ValidateXrPackages(result.Warnings);
            foreach (var warning in result.Warnings)
            {
                logger.Warning(warning);
            }

            logger.Info("Active scene validated: " + result.ScenePath);
            return result;
        }

        private static void ValidateAndroidSettings(ICollection<string> warnings)
        {
            if ((PlayerSettings.Android.targetArchitectures & AndroidArchitecture.ARM64) == 0)
            {
                warnings.Add("ARM64 is not enabled in Android Player Settings. Standalone Quest builds normally require ARM64.");
            }

            var graphicsApis = PlayerSettings.GetGraphicsAPIs(BuildTarget.Android);
            if (!graphicsApis.Contains(GraphicsDeviceType.OpenGLES3) && !graphicsApis.Contains(GraphicsDeviceType.Vulkan))
            {
                warnings.Add("Android graphics APIs contain neither OpenGLES3 nor Vulkan. Review the project's Quest graphics configuration.");
            }
        }

        private static void ValidateXrPackages(ICollection<string> warnings)
        {
            try
            {
                var packages = UnityEditor.PackageManager.PackageInfo.GetAllRegisteredPackages();
                if (packages.All(package => package.name != "com.unity.xr.management"))
                {
                    warnings.Add("XR Plug-in Management is not registered in the project. The build may not initialize XR.");
                }

                if (packages.All(package => package.name != "com.unity.xr.openxr"))
                {
                    warnings.Add("The Unity OpenXR package is not registered in the project. Review the Android XR provider configuration.");
                    return;
                }

                if (!IsAndroidOpenXrLoaderAssigned())
                {
                    warnings.Add("OpenXR appears to be installed but could not be confirmed as the Android XR loader. Verify Project Settings > XR Plug-in Management > Android.");
                }
            }
            catch (Exception)
            {
                warnings.Add("XR package configuration could not be inspected non-destructively. Verify Android OpenXR settings manually.");
            }
        }

        private static bool IsAndroidOpenXrLoaderAssigned()
        {
            Type metadataStoreType = null;
            Type openXrLoaderType = null;
            foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
            {
                metadataStoreType = metadataStoreType ?? assembly.GetType("UnityEditor.XR.Management.Metadata.XRPackageMetadataStore", false);
                openXrLoaderType = openXrLoaderType ?? assembly.GetType("UnityEngine.XR.OpenXR.OpenXRLoader", false);
            }

            if (metadataStoreType == null || openXrLoaderType == null)
            {
                return false;
            }

            var method = metadataStoreType.GetMethod(
                "IsLoaderAssigned",
                BindingFlags.Public | BindingFlags.Static,
                null,
                new[] { typeof(Type), typeof(BuildTargetGroup) },
                null);
            if (method == null)
            {
                return false;
            }

            return (bool)method.Invoke(null, new object[] { openXrLoaderType, BuildTargetGroup.Android });
        }
    }
}
