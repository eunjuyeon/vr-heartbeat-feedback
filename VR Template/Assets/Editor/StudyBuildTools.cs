using System;
using System.IO;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace VRHeartbeatStudy.Editor
{
    /// <summary>
    /// Headless and MenuItem build entry points for creating clean macOS standalone builds.
    /// </summary>
    public static class StudyBuildTools
    {
        [MenuItem("VR Study/Build macOS Standalone")]
        public static void BuildMacOSStandalone()
        {
            string buildDir = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Builds", "macOS"));
            Directory.CreateDirectory(buildDir);
            string outputPath = Path.Combine(buildDir, "VRHeartbeatStudy.app");

            var opts = new BuildPlayerOptions
            {
                scenes = new[]
                {
                    "Assets/Scenes/ForestClearingStudy.unity",
                    "Assets/Scenes/PolarH10TestScene.unity"
                },
                locationPathName = outputPath,
                target = BuildTarget.StandaloneOSX,
                targetGroup = BuildTargetGroup.Standalone,
                options = BuildOptions.None
            };

            BuildReport report = BuildPipeline.BuildPlayer(opts);
            if (report == null || report.summary.result != BuildResult.Succeeded)
            {
                string res = report != null ? report.summary.result.ToString() : "null";
                int errs = report != null ? report.summary.totalErrors : -1;
                throw new Exception($"[StudyBuildTools FAIL] macOS build failed: result={res}, totalErrors={errs}");
            }

            Debug.Log($"BUILD_PASS: macOS Standalone built at {outputPath} ({report.summary.totalSize} bytes)");
        }

        [MenuItem("VR Study/Build Quest 3S Android APK")]
        public static void BuildQuest3SApk()
        {
            string buildDir = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Builds", "Quest3S"));
            Directory.CreateDirectory(buildDir);
            string outputPath = Path.Combine(buildDir, "VRHeartbeatStudy_Quest3S.apk");

            var opts = new BuildPlayerOptions
            {
                scenes = new[]
                {
                    "Assets/Scenes/ForestClearingStudy.unity",
                    "Assets/Scenes/PolarH10TestScene.unity"
                },
                locationPathName = outputPath,
                target = BuildTarget.Android,
                targetGroup = BuildTargetGroup.Android,
                options = BuildOptions.None
            };

            BuildReport report = BuildPipeline.BuildPlayer(opts);
            if (report == null || report.summary.result != BuildResult.Succeeded)
            {
                string res = report != null ? report.summary.result.ToString() : "null";
                int errs = report != null ? report.summary.totalErrors : -1;
                throw new Exception($"[StudyBuildTools FAIL] Quest 3S APK build failed: result={res}, totalErrors={errs}");
            }

            Debug.Log($"BUILD_PASS: Quest 3S APK built at {outputPath} ({report.summary.totalSize} bytes)");
        }
    }
}
