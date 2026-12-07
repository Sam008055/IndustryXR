using System;
using System.IO;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace TwinSight.Editor
{
    public static class TwinSightAndroidCli
    {
        public static void BuildApk()
        {
            const string scenePath = "Assets/TwinSight/Scenes/BulankotronLab.unity";
            const string outputPath = "Build/TwinSightQuest.apk";

            Directory.CreateDirectory(Path.GetDirectoryName(outputPath) ?? "Build");
            var report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
            {
                scenes = new[] { scenePath },
                locationPathName = outputPath,
                target = BuildTarget.Android,
                options = BuildOptions.None
            });

            if (report.summary.result == BuildResult.Succeeded)
            {
                Debug.Log("TwinSight Android CLI build succeeded: " + Path.GetFullPath(outputPath));
                EditorApplication.Exit(0);
                return;
            }

            Debug.LogError("TwinSight Android CLI build failed: " + report.summary.result +
                           " errors=" + report.summary.totalErrors);
            EditorApplication.Exit(1);
        }
    }
}
