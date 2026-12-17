using System;
using System.Collections.Generic;
using System.Linq;
using MapGame.TextRpg;

static class AdaptiveEncounterChecks
{
    public static void Run(Action<string, Action> check)
    {
        check("growth, obtainable reactions and low health change encounter weights", () =>
        {
            var (map, heal, growth, enemy, tool) = Setup();
            var director = new RpgEncounterDirector(map);
            var player = new RpgPlayerState();
            Require(director.Score(growth, player).Weight > director.Score(heal, player).Weight, "full health should prioritize growth");
            player.TakeCombatDamage(75);
            Require(director.Score(heal, player).Weight > director.Score(growth, player).Weight, "low health should prioritize healing");
            Require(director.Score(enemy, player).Weight == 0, "critically injured player should not roll new combat");
            int without = director.Score(growth, player).Weight;
            player.AddItem(tool, 1);
            Require(director.Score(growth, player).Weight == without, "one item unlocked a two-item reaction");
            player.AddItem(tool, 1);
            Require(director.Score(growth, player).Weight > without, "affordable item branch did not gain weight");
        });
        check("close battle outcomes outscore easy wins and one-sided defeats", () =>
        {
            int closeWin = RpgEncounterDirector.CombatResultScore(true, false, 19, 100, 0, 50);
            int closeLoss = RpgEncounterDirector.CombatResultScore(false, false, 0, 100, 5, 50);
            Require(closeWin > RpgEncounterDirector.CombatResultScore(true, false, 80, 100, 0, 50), "close victory not recognized");
            Require(closeLoss > RpgEncounterDirector.CombatResultScore(false, false, 0, 100, 45, 50), "close defeat not recognized");
        });
        check("encounter explanation uses the selected branch and item cost", () =>
        {
            var (map, _, growth, _, tool) = Setup();
            var player = new RpgPlayerState();
            player.TakeCombatDamage(60);
            player.AddItem(tool, 2);
            var reaction = growth.itemInteractions[0];
            reaction.title = "수리";
            var choice = reaction.choices[0];
            choice.label = "계속 수리한다";
            choice.success.healthChange = 8;
            choice.success.rewards.Add(new ItemAmount { item = new RpgItem { displayName = "약초" } });
            var history = new[] { new RpgObservedEncounter { eventId = growth.persistentId } };
            var director = new RpgEncounterDirector(map);
            var explanation = new List<string>();

            var score = director.Score(growth, player, history, explanation: explanation);
            Require(score.Benefit == 57 && score.Variety == 14 && score.Weight == 53 &&
                score.Weight == director.Score(growth, player, history).Weight, "explanation changed the branch weight");
            Require(explanation.Any(line => line.Contains("수리") && line.Contains(choice.label)) &&
                explanation.Any(line => line.Contains("행운") && line.Contains("+36점")) &&
                explanation.Any(line => line.Contains("체력 회복") && line.Contains("+16점")) &&
                explanation.Any(line => line.Contains("약초") && line.Contains("+5점")) &&
                explanation.Any(line => line.Contains("분기 4점 − 소모 4점")) &&
                explanation.Any(line => line.Contains("같은 사건 1건")), "a contribution was missing from the selected branch");

            player.SetItemCount(tool, 1);
            explanation.Clear();
            score = director.Score(growth, player, explanation: explanation);
            Require(score.Benefit == 12 && explanation.Any(line => line.Contains("기본 선택지")) &&
                explanation.All(line => !line.Contains("수리")), "an unavailable branch was credited by the explanation");
        });
        check("combat explanation shows each penalty, the cap, and exclusion reasons", () =>
        {
            var (map, _, _, enemy, _) = Setup();
            var other = new RpgEvent { persistentId = "other", combat = new CombatDefinition() };
            map.adaptiveCombat.Add(other);
            enemy.combat.victory.stats.Add(new StatChange { stat = RpgStat.Strength, amount = 1 });
            var history = new[] { new RpgObservedEncounter { eventId = enemy.persistentId },
                new RpgObservedEncounter { eventId = other.persistentId } };
            var director = new RpgEncounterDirector(map);
            var player = new RpgPlayerState();
            player.TakeCombatDamage(60);
            var explanation = new List<string>();

            var score = director.Score(enemy, player, history, lastScore: 85, cell: RpgEventMap.CellIndex(0, 3), explanation: explanation);
            Require(score.Benefit == 6 && score.Drama == 12 && score.Risk == 28 && score.Variety == 20 &&
                score.RawWeight == -20 && score.Weight == 1, "combat terms do not match the raw and capped weights");
            Require(explanation.Any(line => line.Contains("승리 보상 12점") && line.Contains("+6점")) &&
                explanation.Any(line => line.Contains("긴장") && line.Contains("+12점")) &&
                explanation.Any(line => line.Contains("50% 미만 −16점")) &&
                explanation.Any(line => line.Contains("85점") && line.Contains("−12점")) &&
                explanation.Any(line => line.Contains("다른 전투 1건")), "a combat contribution was missing");

            player.TakeCombatDamage(15);
            explanation.Clear();
            score = director.Score(enemy, player, cell: 0, explanation: explanation);
            Require(score.Weight == 0 && explanation.Any(line => line.Contains("30% 이하")) &&
                explanation.Any(line => line.Contains("1~2행")), "excluded combat did not explain its restrictions");
        });
        check("seeded picks vary across runs but preview and revisits never remap an observed cell", () =>
        {
            var (map, _, _, _, _) = Setup();
            var director = new RpgEncounterDirector(map);
            var player = new RpgPlayerState();
            int cell = RpgEventMap.CellIndex(1, 3);
            Require(Enumerable.Range(1, 60).Select(seed => director.Pick(player, seed, cell, null, 0)).Distinct().Count() > 1,
                "the seed did not change assignments");
            var session = new RpgEventSession(player, 837);
            Require(session.TryEnter(map, 0, 1, out _) && session.TryChoose(0, out _), "start failed");
            Require(session.GetObservedEvent(1, 3) == null && session.ObservedCount == 0, "query materialized an unseen event");
            Require(session.TryVisit(map, 1, 3, out _), "observation failed");
            var observed = session.ActiveEvent;
            Require(!session.TryVisit(map, 1, 4, out _) && session.ObservedCount == 1, "rejected move created another observation");
            while (session.IsInCombat) Require(session.TryChoose(2, out _), "battle could not finish");
            if (session.HasPendingChoice) Require(session.TryChoose(0, out _), "resolution failed");
            player.TakeCombatDamage(10);
            Require(session.TryVisit(map, 1, 3, out _) && session.GetObservedEvent(1, 3) == observed &&
                !session.HasPendingChoice && session.ObservedCount == 1, "revisit remapped a completed cell");
        });
        check("progress restores the observed event and rejects missing or forged assignments", () =>
        {
            var (map, _, _, _, _) = Setup();
            var initial = new RpgPlayerState();
            var catalog = new RpgProgressCatalog(map, initial);
            var session = new RpgEventSession(initial.Copy(), 72);
            Require(session.TryEnter(map, 3, 4, out _), "event did not open");
            var saved = RpgProgressStore.Capture(catalog, session, 3, 4);
            Require(catalog.Validate(saved, out _), "valid discovery refused");
            var loaded = RpgEventSession.FromProgress(RpgPlayerState.FromProgress(saved.player, catalog), map, saved.session);
            Require(loaded.ActiveEvent == session.ActiveEvent && loaded.EncounterSeed == 72 && loaded.ObservedCount == 1, "resume replaced discovery");
            string id = saved.session.observations[0].eventId;
            saved.session.observations[0].eventId = "missing";
            Require(!catalog.Validate(saved, out _), "unknown observed ID accepted");
            saved.session.observations[0].eventId = id;
            saved.session.observations.Add(saved.session.observations[0]);
            Require(!catalog.Validate(saved, out _), "duplicate observed cell accepted");
            saved.session.observations.Clear();
            Require(!catalog.Validate(saved, out _), "pending observation could disappear");
        });
        check("legacy saves and authored map cells keep their original event", () =>
        {
            var (map, heal, _, enemy, _) = Setup();
            map.overrides.Add(new CellEvent { column = 2, row = 2, encounter = enemy });
            var player = new RpgPlayerState();
            map.adaptiveEncounters = false;
            var old = new RpgProgressCatalog(map, player);
            var session = new RpgEventSession(player);
            Require(session.TryEnter(map, 0, 1, out _), "legacy start failed");
            var save = RpgProgressStore.Capture(old, session, 0, 1);
            save.session.observations = null;
            map.adaptiveEncounters = true;
            var current = new RpgProgressCatalog(map, player);
            Require(current.Validate(save, out _), "same legacy layout invalidated");
            var seeded = new RpgEventSession(player, 72);
            Require(seeded.TryEnter(map, 0, 1, out _) && seeded.ActiveEvent == heal && seeded.ObservedCount == 0, "A1 changed");
            seeded.TryChoose(0, out _);
            Require(seeded.TryEnter(map, 2, 2, out _) && seeded.ActiveEvent == enemy && seeded.ObservedCount == 0, "fixed battle changed");
        });
    }

    private static (RpgEventMap map, RpgEvent heal, RpgEvent growth, RpgEvent enemy, RpgItem tool) Setup()
    {
        var heal = new RpgEvent { persistentId = "heal" };
        heal.choices[0].success.healthChange = 20;
        var growth = new RpgEvent { persistentId = "growth" };
        growth.choices[0].success.stats.Add(new StatChange { stat = RpgStat.Strength, amount = 1 });
        var tool = new RpgItem { persistentId = "resin" };
        tool.tags.Add(new ItemTagLevel { tag = "Adhesive", level = 1 });
        var interaction = new ItemInteraction { requiredTag = "Adhesive", amount = 2 };
        interaction.choices[0].success.stats.Add(new StatChange { stat = RpgStat.Luck, amount = 3 });
        growth.itemInteractions.Add(interaction);
        var enemy = new RpgEvent { persistentId = "enemy", combat = new CombatDefinition { maxHealth = 24 } };
        var map = new RpgEventMap { persistentId = "adaptive", adaptiveEncounters = true };
        map.defaultEvents.Add(heal); map.defaultEvents.Add(growth);
        map.adaptiveCombat.Add(enemy);
        return (map, heal, growth, enemy, tool);
    }

    private static void Require(bool value, string reason)
    { if (!value) throw new InvalidOperationException(reason); }
}
