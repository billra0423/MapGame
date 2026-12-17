using System;
using UnityEditor;
using UnityEngine;

namespace MapGame.TextRpg.Editor
{
    public static class CombatStampDevelopmentChecks
    {
        public static void RunLayoutBatch()
        {
            try { CombatStampSceneInstaller.Install(); CombatStampPreviewChecks.Run(); EditorApplication.Exit(0); }
            catch (Exception error) { Debug.LogException(error); EditorApplication.Exit(1); }
        }

        public static void RunFinalBatch()
        {
            try
            {
                CombatStampSceneInstaller.Install();
                CombatFeatureChecks.Run();
                MapGame.MapStamps.Editor.MapStampChecks.Run();
                CombatStampPreviewChecks.Run();
                CombatStampPlayModeChecks.RunBatch();
            }
            catch (Exception error) { Debug.LogException(error); EditorApplication.Exit(1); }
        }

        public static void RunBatch()
        {
            try
            {
                CombatStampSceneInstaller.Install();
                CombatFeatureChecks.Run();
                MapGame.MapStamps.Editor.MapStampChecks.Run();
                RpgProgressChecks.Run();
                RpgIntegrationChecks.Run();
                MapGame.Notebook.Editor.NotebookChecks.Run();
                EditorApplication.Exit(0);
            }
            catch (Exception error) { Debug.LogException(error); EditorApplication.Exit(1); }
        }
    }
}
