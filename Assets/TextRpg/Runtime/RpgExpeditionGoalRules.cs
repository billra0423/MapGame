using System;
using System.Collections.Generic;

namespace MapGame.TextRpg
{
    // The first expedition is a short, authored route. Completion follows saved facts,
    // never a visit counter or a UI button, and grants no repeatable reward.
    public static class RpgExpeditionGoalRules
    {
        public const int RequiredCells = 6;
        public const int WolfColumn = 2, WolfRow = 2;
        public const int SpringColumn = 5, SpringRow = 4;

        public static bool IsComplete(RpgEventSession session)
            => session != null && session.CompletedCellCount >= RequiredCells
                && session.IsCombatCellCompleted(WolfColumn, WolfRow)
                && session.IsCellCompleted(SpringColumn, SpringRow);

        internal static bool HasRequiredCompletion(ICollection<int> cells, RpgEventMap map)
            => cells != null && cells.Count >= RequiredCells && map != null
                && map.GetEvent(WolfColumn, WolfRow)?.combat != null
                && cells.Contains(RpgEventMap.CellIndex(WolfColumn, WolfRow))
                && cells.Contains(RpgEventMap.CellIndex(SpringColumn, SpringRow));

        public static string Status(RpgEventSession session)
        {
            if (session == null) return "첫 원정 · 탐사 준비";
            string wolf = session.IsCombatCellCompleted(WolfColumn, WolfRow) ? "완료" : "미완";
            string spring = session.IsCellCompleted(SpringColumn, SpringRow) ? "완료" : "미완";
            return $"첫 원정  {Math.Min(RequiredCells, session.CompletedCellCount)}/{RequiredCells}칸\n늑대 {wolf} · 약초샘 {spring}";
        }

        public static string CompletionSummary(RpgEventSession session)
            => $"서로 다른 {session.CompletedCellCount}칸의 사건을 마쳤습니다.\nC2 늑대 제압 · F4 약초샘 조사 완료\n\n"
                + $"현재 체력 {session.Player.Health}/{session.Player.MaxHealth}\n첫 원정 기록을 저장하고 탐험을 계속하세요.";
    }
}
