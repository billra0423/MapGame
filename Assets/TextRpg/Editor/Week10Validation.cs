using System;
using UnityEditor;
using UnityEngine;

namespace MapGame.TextRpg.Editor
{
    public static class Week10Validation
    {
        public static void RunBatch()
        {
            try
            {
                Week10SceneInstaller.Install();
                BalanceRouteChecks.Run();
                ExpeditionGoalChecks.Run();
                RpgProgressChecks.Run();
                RpgIntegrationChecks.Run();
                CombatFeatureChecks.Run();
                MapGame.MapStamps.Editor.MapStampChecks.Run();
                MapGame.Notebook.Editor.NotebookChecks.Run();
                EditorApplication.Exit(0);
            }
            catch (Exception error) { Debug.LogException(error); EditorApplication.Exit(1); }
        }
    }
}
