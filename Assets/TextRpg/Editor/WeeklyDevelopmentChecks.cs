using System;
using UnityEditor;
using UnityEngine;

namespace MapGame.TextRpg.Editor
{
    public static class WeeklyDevelopmentChecks
    {
        public static void RunPreviewAndPlayBatch()
        {
            try { RpgProgressPreviewChecks.Run(); RpgPlayModeChecks.RunBatch(); }
            catch (Exception error) { Debug.LogException(error); EditorApplication.Exit(1); }
        }

        // One editor process imports the code, authors the real controls, then checks persistence and regressions.
        public static void RunBatch()
        {
            try
            {
                RpgProgressSceneInstaller.Install();
                RpgProgressChecks.Run();
                RpgIntegrationChecks.Run();
                MapGame.Notebook.Editor.NotebookChecks.Run();
                RpgProgressPreviewChecks.Run();
                RpgPlayModeChecks.RunBatch();
            }
            catch (Exception error)
            {
                Debug.LogException(error);
                EditorApplication.Exit(1);
            }
        }
    }
}
