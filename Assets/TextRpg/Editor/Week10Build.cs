using System;
using System.IO;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace MapGame.TextRpg.Editor
{
    public static class Week10Build
    {
        public static void BuildBatch()
        {
            try
            {
                Directory.CreateDirectory("Builds/Week10/MapMaker-Windows");
                var report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
                {
                    scenes = new[] { "Assets/Scenes/Map.unity" },
                    locationPathName = "Builds/Week10/MapMaker-Windows/MapMaker.exe",
                    target = BuildTarget.StandaloneWindows64,
                    options = BuildOptions.Development | BuildOptions.CompressWithLz4
                });
                Directory.CreateDirectory("Docs/Development/Week10");
                string result = "Result: " + report.summary.result + "\nErrors: " + report.summary.totalErrors
                    + "\nWarnings: " + report.summary.totalWarnings + "\nBytes: " + report.summary.totalSize
                    + "\nDuration: " + report.summary.totalTime + "\nOutput: " + Path.GetFullPath(report.summary.outputPath) + "\n";
                File.WriteAllText("Docs/Development/Week10/build-result.txt", result);
                if (report.summary.result != BuildResult.Succeeded) throw new InvalidOperationException("Windows build failed. " + result);
                EditorApplication.Exit(0);
            }
            catch (Exception error) { Debug.LogException(error); EditorApplication.Exit(1); }
        }
    }
}
