using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using Keen.Game2.Simulation.GameSystems.Contracts;
using Keen.Game2.Simulation.GameSystems.Encounters;
using Keen.Game2.Simulation.GameSystems.Missions;
using Keen.Game2.Simulation.GameSystems.Missions.Objectives.Core;
using Keen.Game2.Simulation.GameSystems.Ownership;
using Keen.VRage.Core.Game.Systems;
using Keen.VRage.DCS.Components;

namespace KemikRecovery;

internal static class Completion
{
    private static readonly Guid VallationFlight = new("0995fa53-5d31-45b2-924f-c6b407565866");
    private sealed record Target(string Key, string Label, HashSet<string> Names, Action<bool> Run);

    internal static void Run(Session session, string[] words)
    {
        if (session == null) throw new InvalidOperationException("World is not loaded.");
        RunWorld(session.SessionComponents.Get<ContractSessionComponent>(), session.SessionComponents.TryGet<MissionSessionComponent>(), words);
    }

    private static void RunWorld(ContractSessionComponent contracts, MissionSessionComponent mission, string[] words)
    {
        bool list = words.Length >= 2 && string.Equals(words[1], "list", StringComparison.OrdinalIgnoreCase);
        string scope = words[^1].ToLowerInvariant();
        if (!list && (words.Length < 3 || scope is not ("all" or "status")))
        {
            Plugin.Log("Use completer <mission name> all, completer <mission name> status, or completer list [text].");
            return;
        }
        string query = list ? string.Join(" ", words.Skip(2)) : string.Join(" ", words, 1, words.Length - 2);
        if (query.Length >= 2 && query[0] == '"' && query[^1] == '"') query = query[1..^1].Trim();
        if (!list && query.Length == 0) { Plugin.Log("Enter one mission name or a listed ID."); return; }
        var targets = Catalog(contracts, mission);
        if (list)
        {
            var rows = targets.Where(t => t.Names.Any(n => n.Contains(query, StringComparison.OrdinalIgnoreCase))).ToArray();
            foreach (var row in rows) Plugin.Log($"{row.Key} | {row.Label}");
            Plugin.Log($"{rows.Length} matching targets.");
            return;
        }
        var hits = targets.Where(t => t.Names.Contains(query)).ToArray();
        if (hits.Length != 1)
        {
            Plugin.Log(hits.Length == 0 ? "Mission not found. Use completer list <part of name>."
                : "Ambiguous mission. Choose one: " + string.Join(", ", hits.Select(t => t.Key)));
            return;
        }
        hits[0].Run(scope == "all");
    }

    private static List<Target> Catalog(ContractSessionComponent contracts, MissionSessionComponent mission)
    {
        var arrival = mission?.TryGetObjective("VallationStation");
        bool flightFound = false;
        var targets = new List<Target>();
        foreach (var id in contracts.GetContractIds())
        {
            var data = contracts.GetContractData(id);
            string key = "mission " + id;
            string label = MissionTitles.Display(data.Definition.Title);
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { key };
            MissionTitles.Add(names, data.Definition.Title);
            if (!string.IsNullOrWhiteSpace(data.Definition.DebugNameShort)) names.Add(data.Definition.DebugNameShort);
            bool flight = data.Definition.Guid == VallationFlight;
            if (flight)
            {
                flightFound = true;
                names.Add("Vallation");
                names.Add("Vallation Station");
                if (IsArrival(arrival, id)) MissionTitles.Add(names, arrival.Title);
            }
            targets.Add(new(key, label, names, apply =>
            {
                if (flight && !IsArrival(arrival, id))
                    throw new InvalidOperationException("The Vallation tutorial objective could not be verified in this world.");
                var objectives = mission?.Objectives.Where(o => o.Contract == id && o.State == MissionObjectiveState.Active).ToList() ?? new();
                if (flight && !objectives.Contains(arrival)) objectives.Add(arrival);
                CompleteContract(contracts, id, data.Endless, mission, objectives, label, apply);
            }));
        }
        if (mission == null) return targets;
        foreach (var objective in mission.Objectives)
        {
            if (objective.Contract != default || string.IsNullOrWhiteSpace(objective.Id) || (flightFound && objective == arrival)) continue;
            string key = "objective " + objective.Id;
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { key };
            MissionTitles.Add(names, objective.Title);
            targets.Add(new(key, MissionTitles.Display(objective.Title), names, apply =>
            {
                Plugin.Log($"{key}: shared objective={objective.State}.");
                if (!apply) return;
                SetObjectives(mission, new[] { objective });
                Save(key, objective.State == MissionObjectiveState.Completed);
            }));
        }
        return targets;
    }

    private static bool IsArrival(MissionObjective objective, ContractId id) =>
        objective != null && (objective.Contract == default || objective.Contract == id)
        && (string)objective.Title.TextId == "FTUEObj7aTitle" && (string)objective.Description.TextId == "FTUEObj7aDesc";

    private static void CheckObjectives(IEnumerable<MissionObjective> objectives)
    {
        foreach (var objective in objectives)
            if (objective.State is not (MissionObjectiveState.Active or MissionObjectiveState.Completed))
                throw new InvalidOperationException($"Objective {objective.Id} is {objective.State}. Only active objectives can be repaired.");
    }

    private static void SetObjectives(MissionSessionComponent mission, IEnumerable<MissionObjective> objectives)
    {
        CheckObjectives(objectives);
        foreach (var objective in objectives.Where(o => o.State == MissionObjectiveState.Active))
        {
            // Notify clients without running the global campaign victory check for an administrative repair.
            objective.State = MissionObjectiveState.Completed;
            mission.NotifyObjectiveStateChanged(objective);
        }
    }

    private static void CompleteContract(ContractSessionComponent contracts, ContractId id, bool repeatable,
        MissionSessionComponent mission, List<MissionObjective> objectives, string label, bool apply)
    {
        var storage = contracts._storage as HostContractStorageSessionComponent
            ?? throw new InvalidOperationException("Host contract storage is unavailable.");
        var players = contracts._identities.GetPlayerIdentityIds().Distinct().ToArray();
        if (players.Length == 0) throw new InvalidOperationException("World identities are not loaded.");
        var mode = AccessTools.PropertyGetter(AccessTools.TypeByName("Y51_SE2Online.SyncEngine.HostWorld"), "HostContracts")
            ?.Invoke(null, null)?.ToString();
        if (mode is not ("Faction" or "Own" or "Shared")) throw new InvalidOperationException("Unknown contract storage mode.");
        bool shared = mode == "Shared";
        ContractPerPlayerData Record(IdentityId p) => shared ? storage.GetSharedData() : storage.GetPlayerData(p);
        PlayerContractsStateModel Model(IdentityId p) => contracts.GetContractsStateFor(p);
        bool Completed(IdentityId p) => Record(p).CompletedContracts.Contains(id) && Model(p).CompletedContracts.Contains(id);
        var key = $"mission {id} ({label})";
        Plugin.Log($"{key}: completed={players.Count(Completed)}/{players.Length}, repeatable={repeatable}.");
        foreach (var objective in objectives) Plugin.Log($"HUD {objective.Id}: {objective.State}.");
        if (!apply) return;
        if (repeatable) throw new InvalidOperationException("A repeatable contract cannot be permanently completed.");
        if (contracts._contractPendingRemoval.ContainsKey(id)) throw new InvalidOperationException("This contract is being removed.");
        CheckObjectives(objectives);

        // Warm all replicated models and compare them with the save before the first write.
        foreach (var p in players)
        {
            var model = Model(p);
            var record = Record(p);
            if (model.CompletedContracts.Contains(id) != record.CompletedContracts.Contains(id)
                || model.AcceptedContracts.Contains(id) != record.AcceptedContracts.Contains(id)
                || model.FinishedContracts.Contains(id) != record.FinishedContracts.Contains(id)
                || model.FailedContracts.Any(f => f.Contract == id) != record.FailedContracts.Any(f => f.Contract == id)
                || model.FocusedContracts.Contains(id) != storage.GetPlayerData(p).FocusedContracts.Contains(id))
                throw new InvalidOperationException("The saved and replicated records disagree. No changes applied.");
        }
        // Each native operation changes shared storage once and updates the selected player models.
        var focused = players.Where(p => Model(p).FocusedContracts.Contains(id)).ToArray();
        var accepted = players.Where(p => Model(p).AcceptedContracts.Contains(id)).ToArray();
        var finished = players.Where(p => Model(p).FinishedContracts.Contains(id)).ToArray();
        var failed = players.Where(p => Model(p).FailedContracts.Any(f => f.Contract == id)).ToArray();
        var missing = players.Where(p => !Model(p).CompletedContracts.Contains(id)).ToArray();
        if (focused.Length > 0) storage.RemoveFocused(focused, id);
        if (accepted.Length > 0) storage.RemoveAccepted(accepted, id);
        if (finished.Length > 0) storage.RemoveFinished(finished, id);
        if (failed.Length > 0) storage.RemoveFailed(failed, id);
        if (missing.Length > 0) storage.AddCompleted(missing, id);
        SetObjectives(mission, objectives);
        int done = players.Count(Completed);
        bool clean = players.All(p =>
        {
            var model = Model(p);
            var record = Record(p);
            return !model.AcceptedContracts.Contains(id) && !record.AcceptedContracts.Contains(id)
                && !model.FinishedContracts.Contains(id) && !record.FinishedContracts.Contains(id)
                && !model.FailedContracts.Any(f => f.Contract == id) && !record.FailedContracts.Any(f => f.Contract == id)
                && !model.FocusedContracts.Contains(id) && !storage.GetPlayerData(p).FocusedContracts.Contains(id);
        });
        Plugin.Log($"{key}: completed={done}/{players.Length}.");
        Save(key, clean && done == players.Length && objectives.All(o => o.State == MissionObjectiveState.Completed));
    }

    private static void Save(string key, bool ready) => Plugin.Save(ok =>
        Plugin.Log(!ok ? $"{key}: world save unconfirmed. Repeat after the current save."
            : ready ? $"{key}: verified and saved." : $"{key}: partial repair saved. Check status."));
}
