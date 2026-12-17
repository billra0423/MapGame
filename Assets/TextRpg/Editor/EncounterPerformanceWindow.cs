using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;
using Debug = UnityEngine.Debug;
using Object = UnityEngine.Object;

namespace MapGame.TextRpg.Editor
{
    public sealed class EncounterPerformanceWindow : EditorWindow
    {
        private const string MapPath = "Assets/TextRpg/Examples/Example Event Map.asset";
        private const int Samples = 2000;
        private RpgEventMap map;
        private RpgEncounterDirector scorer;
        private RpgPlayerState profile;
        private int column = 4, row = 5, health = 80;
        private readonly HashSet<RpgEvent> expandedCandidates = new HashSet<RpgEvent>();
        private Vector2 scroll;
        private string benchmark;

        [MenuItem("Tools/Text RPG/Encounter Scores and Performance")]
        private static void Open() => GetWindow<EncounterPerformanceWindow>("사건 점수와 성능");

        private void OnEnable()
        {
            map = AssetDatabase.LoadAssetAtPath<RpgEventMap>(MapPath);
            profile = InitialPlayer();
            if (map != null) scorer = new RpgEncounterDirector(map);
        }

        private void OnGUI()
        {
            if (scorer == null) { EditorGUILayout.HelpBox("예제 지도를 찾을 수 없습니다.", MessageType.Warning); return; }
            var controller = EditorApplication.isPlaying ? Object.FindFirstObjectByType<RpgEventController>() : null;
            var player = controller == null ? profile : controller.Player;
            EditorGUILayout.LabelField(controller == null ? "편집 모드 · 시작 스탯과 가방" : "Play 모드 · 현재 스탯과 가방", EditorStyles.boldLabel);
            if (controller == null)
            {
                health = EditorGUILayout.IntSlider("체력", health, 1, player.MaxHealth);
                SetHealth(player, health);
            }
            else EditorGUILayout.LabelField("체력 / 적응형 관측 / 최근 결과 점수",
                $"{player.Health}/{player.MaxHealth} / {controller.Session.ObservedCount} / {controller.Session.LastExperienceScore}");
            column = EditorGUILayout.IntSlider("열 (A=0)", column, 0, RpgEventMap.Columns - 1);
            row = EditorGUILayout.IntSlider("행", row, 1, RpgEventMap.Rows);

            var observed = controller?.Session.GetObservedEvent(column, row);
            string status = !map.CanDiscover(column, row) ? $"고정 사건 · {map.GetEvent(column, row).title}"
                : controller != null && controller.Session.EncounterSeed == 0 ? "기존 저장의 고정 배치"
                : observed != null ? $"이미 관측됨 · {observed.title}"
                : "첫 진입 전에만 아래 가중치를 사용합니다.";
            EditorGUILayout.HelpBox(status, MessageType.Info);
            if (GUILayout.Button($"추첨 {Samples:N0}회 측정")) benchmark = Measure(map, player);
            if (!string.IsNullOrEmpty(benchmark)) EditorGUILayout.TextArea(benchmark);
            EditorGUILayout.LabelField("후보별 점수와 사건 내용", EditorStyles.boldLabel);
            scroll = EditorGUILayout.BeginScrollView(scroll);
            int cell = (row - 1) * RpgEventMap.Columns + column;
            var ranked = scorer.Candidates.Select(candidate =>
                (candidate, score: controller == null ? scorer.Score(candidate, player, cell: cell) :
                    controller.Session.PreviewScore(scorer, candidate, column, row))).OrderByDescending(entry => entry.score.Weight).ToArray();
            int total = ranked.Sum(entry => entry.score.Weight);
            foreach (var entry in ranked)
            {
                var candidate = entry.candidate;
                var score = entry.score;
                double chance = total == 0 ? 0 : 100.0 * score.Weight / total;
                EditorGUILayout.BeginVertical(EditorStyles.helpBox);
                bool expanded = EditorGUILayout.Foldout(expandedCandidates.Contains(candidate),
                    $"{candidate.title} · {score.Weight}점 · {chance:F1}%", true);
                string estimate = candidate.combat == null ? "" : $" · 예상 잔여 HP {score.ProjectedHealth}";
                GUILayout.Label($"이득 {score.Benefit} · 긴장 {score.Drama} · 위험 -{score.Risk} · 반복 -{score.Variety}{estimate}",
                    EditorStyles.wordWrappedMiniLabel);
                if (expanded)
                {
                    expandedCandidates.Add(candidate);
                    EditorGUILayout.Space(4);
                    var explanation = new List<string>();
                    if (controller == null) scorer.Score(candidate, player, cell: cell, explanation: explanation);
                    else controller.Session.PreviewScore(scorer, candidate, column, row, explanation);
                    DrawScoreDetails(score, explanation);
                    EditorGUILayout.Space(6);
                    DrawCandidateDetails(candidate, player);
                }
                else expandedCandidates.Remove(candidate);
                EditorGUILayout.EndVertical();
            }
            EditorGUILayout.EndScrollView();
        }

        private static void DrawScoreDetails(RpgEncounterScore score, List<string> explanation)
        {
            EditorGUILayout.LabelField("점수 계산 근거", EditorStyles.boldLabel);
            DrawText($"기본 {RpgEncounterScore.BaseWeight} + 이득 {score.Benefit} + 긴장 {score.Drama} − 위험 {score.Risk} − 반복 {score.Variety} = {score.RawWeight}점");
            foreach (string line in explanation) DrawText(line);
            if (score.Weight == 0) DrawText("최종 0점 · 추첨 제외");
            else if (score.Weight != score.RawWeight) DrawText($"1~120점 범위 적용 · 최종 {score.Weight}점");
        }

        private static void DrawCandidateDetails(RpgEvent candidate, RpgPlayerState player)
        {
            EditorGUILayout.LabelField("사건 내용", EditorStyles.boldLabel);
            DrawText(candidate.narrative);
            if (candidate.combat != null)
            {
                var enemy = candidate.combat;
                EditorGUILayout.Space(4);
                EditorGUILayout.LabelField($"전투 상대 · {enemy.enemyName}", EditorStyles.boldLabel);
                DrawText($"체력 {enemy.maxHealth} · 공격 {enemy.attack} · 방어 {enemy.defense} · 민첩 {enemy.agility} · 집중 {enemy.focus}");
                DrawOutcome("승리", enemy.victory);
                DrawText("패배하면 쓰러져 탐험이 멈춥니다. 도주에 성공하면 보상 없이 칸을 떠납니다.");
                return;
            }

            EditorGUILayout.Space(4);
            EditorGUILayout.LabelField("기본 선택지", EditorStyles.boldLabel);
            DrawChoices(candidate.choices, player);
            foreach (var interaction in candidate.itemInteractions)
            {
                EditorGUILayout.Space(4);
                EditorGUILayout.LabelField($"아이템 분기 · {interaction.title}", EditorStyles.boldLabel);
                string cost = interaction.consume ? "사용 시 소모" : "사용 후 보존";
                DrawText($"{interaction.requiredTag} 레벨 {interaction.minimumLevel} 이상인 아이템 {interaction.amount}개 필요 · {cost}");
                DrawText(interaction.narrative?.Replace("{item}", "사용한 아이템"));
                DrawChoices(interaction.choices, player);
            }
        }

        private static void DrawChoices(List<EventChoice> choices, RpgPlayerState player)
        {
            foreach (var choice in choices)
            {
                EditorGUILayout.Space(3);
                DrawText($"• {choice.label}");
                DrawText(choice.description);
                if (choice.useStatCheck)
                {
                    int stat = player.GetStat(choice.checkStat);
                    string check = stat >= choice.minimumStat ? "성공" : "실패";
                    DrawText($"{RpgPlayerState.StatName(choice.checkStat)} {choice.minimumStat} 이상 필요 · 현재 {stat} ({check})");
                    DrawOutcome("성공", choice.success);
                    DrawOutcome("실패", choice.failure);
                }
                else DrawOutcome("결과", choice.success);
            }
        }

        private static void DrawOutcome(string label, EventOutcome outcome)
        {
            var effects = new List<string> { label };
            if (outcome.healthChange != 0) effects.Add($"체력 {outcome.healthChange:+0;-0}");
            if (outcome.maxHealthChange != 0) effects.Add($"최대 체력 {outcome.maxHealthChange:+0;-0}");
            foreach (var change in outcome.stats)
                if (change.amount != 0) effects.Add($"{RpgPlayerState.StatName(change.stat)} {change.amount:+0;-0}");
            foreach (var reward in outcome.rewards)
                effects.Add($"{reward.item.displayName} {reward.amount}개 획득");
            DrawText(string.Join(" · ", effects));
            DrawText(outcome.narrative);
        }

        private static void DrawText(string text)
        {
            if (!string.IsNullOrWhiteSpace(text)) GUILayout.Label(text, EditorStyles.wordWrappedLabel);
        }

        internal static RpgPlayerState InitialPlayer()
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/TextRpg/Examples/TextRpgPlayer.prefab");
            var source = prefab == null ? null : prefab.GetComponent<RpgEventController>();
            var player = new RpgPlayerState();
            if (source != null)
                foreach (var stack in source.Player.Inventory)
                    if (stack != null && stack.item != null && stack.amount > 0) player.AddItem(stack.item, stack.amount);
            SetHealth(player, source == null ? 80 : source.Player.Health);
            return player;
        }

        internal static void SetHealth(RpgPlayerState player, int value)
            => typeof(RpgPlayerState).GetField("health", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
                .SetValue(player, value);

        internal static string Measure(RpgEventMap map, RpgPlayerState player)
        {
            var director = new RpgEncounterDirector(map);
            var seen = new List<RpgObservedEncounter>();
            var clock = new Stopwatch();
            for (int sample = 0; sample < 100; sample++) director.Pick(player, sample + 1, 64, seen, 0);
            long before = GC.GetAllocatedBytesForCurrentThread();
            clock.Start();
            for (int sample = 0; sample < Samples; sample++) director.Pick(player, sample + 1, 64, seen, 0);
            clock.Stop();
            long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
            double pickTime = clock.Elapsed.TotalMilliseconds;

            var initial = InitialPlayer();
            var cached = new RpgProgressCatalog(map, initial);
            var session = new RpgEventSession(initial);
            if (!session.TryEnter(map, 0, 1, out string error)) throw new InvalidOperationException(error);
            const int saves = 200;
            var saved = RpgProgressStore.Capture(cached, session, 0, 1);
            cached.Validate(saved, out _);
            clock.Restart();
            for (int sample = 0; sample < saves; sample++) new RpgProgressCatalog(map, initial).Validate(saved, out _);
            clock.Stop();
            double rebuild = clock.Elapsed.TotalMilliseconds;
            clock.Restart();
            for (int sample = 0; sample < saves; sample++) cached.Validate(saved, out _);
            clock.Stop();
            return $"후보 {director.Candidates.Count}종 · 추첨 {Samples}회 / {pickTime:F2} ms / {allocated} B\n"
                + $"저장 구조 검증 {saves}회 · 카탈로그 재구성 {rebuild:F2} ms / 재사용 {clock.Elapsed.TotalMilliseconds:F2} ms\n"
                + "에디터 CPU 측정. 디스크·프레임·GPU 시간은 별도입니다.";
        }

        internal static void VerifyAndMeasure()
        {
            var map = AssetDatabase.LoadAssetAtPath<RpgEventMap>(MapPath);
            if (!map.adaptiveEncounters || map.CanDiscover(4, 3)) throw new InvalidOperationException("The authored demo route was not pinned.");
            var player = InitialPlayer();
            var catalog = new RpgProgressCatalog(map, player);
            var session = new RpgEventSession(player, 731);
            if (!session.TryEnter(map, 1, 3, out string error)) throw new InvalidOperationException(error);
            var observed = session.ActiveEvent;
            string directory = Path.GetFullPath("Temp/Week11-" + Guid.NewGuid().ToString("N"));
            string path = Path.Combine(directory, "progress.json");
            var saved = RpgProgressStore.Capture(catalog, session, 1, 3);
            if (!RpgProgressStore.TrySave(path, saved, catalog, out error) ||
                !RpgProgressStore.TryLoad(path, catalog, out RpgProgress loaded, out error) ||
                loaded.session.observations.Count != 1 || loaded.session.observations[0].eventId != observed.persistentId)
                throw new InvalidOperationException("Observation JSON roundtrip failed. " + error);
            var scorer = new RpgEncounterDirector(map);
            var battle = scorer.Candidates.First(candidate => candidate.combat != null);
            SetHealth(player, 20);
            if (scorer.Score(battle, player).Weight != 0) throw new InvalidOperationException("Critical HP admitted a random battle.");
            Directory.CreateDirectory("Docs/Development/Week11");
            string measurement = Measure(map, InitialPlayer());
            File.WriteAllText("Docs/Development/Week11/encounter-performance.txt",
                "PASS 실제 Unity 에셋 가중 배치 및 관측 JSON 복원\nPASS 고정 원정 경로 및 저체력 전투 제한\n" + measurement + "\n");
            Debug.Log(measurement);
        }
    }

    public static class Week11Validation
    {
        public static void RunBatch()
        {
            try
            {
                EncounterPerformanceWindow.VerifyAndMeasure();
                ExpeditionGoalChecks.Run();
                BalanceRouteChecks.Run();
                RpgProgressChecks.Run();
                RpgIntegrationChecks.Run();
                CombatFeatureChecks.Run();
                MapGame.MapStamps.Editor.MapStampChecks.Run();
                MapGame.Notebook.Editor.NotebookChecks.Run();
                Week10Build.BuildBatch();
            }
            catch (Exception error) { Debug.LogException(error); EditorApplication.Exit(1); }
        }
    }
}
