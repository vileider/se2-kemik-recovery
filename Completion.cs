using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using Keen.Game2.Simulation.GameSystems.Contracts;
using Keen.Game2.Simulation.GameSystems.Encounters;
using Keen.Game2.Simulation.GameSystems.Missions;
using Keen.Game2.Simulation.GameSystems.Missions.Objectives.Core;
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
        // Resolve every model before changing a shared record: a newly constructed model copies that record.
        var entries = players.Select(p =>
        {
            var own = storage.GetPlayerData(p);
            var record = shared ? storage.GetSharedData() : own;
            var model = contracts.GetContractsStateFor(p);
            var saved = new ContractEntries<ContractPerPlayerData.FailedContract>(record.CompletedContracts,
                record.AcceptedContracts, record.FinishedContracts, record.FailedContracts, f => f.Contract, own.FocusedContracts);
            var live = new ContractEntries<PlayerContractsStateModel.FailedContract>(model.CompletedContracts,
                model.AcceptedContracts, model.FinishedContracts, model.FailedContracts, f => f.Contract, model.FocusedContracts);
            return (Saved: saved, Live: live);
        }).ToArray();
        var counts = entries.Select(e => (Saved: e.Saved.Read(id), Live: e.Live.Read(id))).ToArray();
        int completed = counts.Count(c => c.Saved.Completed > 0 && c.Live.Completed > 0);
        int mismatches = counts.Count(c => c.Saved != c.Live);
        var key = $"mission {id} ({label})";
        Plugin.Log($"{key}: completed={completed}/{players.Length}, mismatched records={mismatches}/{players.Length}, repeatable={repeatable}.");
        foreach (var objective in objectives) Plugin.Log($"HUD {objective.Id}: {objective.State}.");
        if (!apply) return;
        if (repeatable) throw new InvalidOperationException("A repeatable contract cannot be permanently completed.");
        if (contracts._contractPendingRemoval.ContainsKey(id)) throw new InvalidOperationException("This contract is being removed.");
        CheckObjectives(objectives);

        foreach (var entry in entries)
        {
            entry.Saved.Complete(id);
            entry.Live.Complete(id);
        }
        int done = entries.Count(e => e.Saved.Read(id) == ContractCounts.Done && e.Live.Read(id) == ContractCounts.Done);
        if (done == players.Length) SetObjectives(mission, objectives);
        Plugin.Log($"{key}: completed={done}/{players.Length}.");
        foreach (var objective in objectives) Plugin.Log($"HUD {objective.Id}: {objective.State}.");
        Save(key, done == players.Length && objectives.All(o => o.State == MissionObjectiveState.Completed));
    }

    private static void Save(string key, bool ready) => Plugin.Save(ok =>
        Plugin.Log(!ok ? $"{key}: world save unconfirmed. Repeat after the current save."
            : ready ? $"{key}: verified and saved." : $"{key}: partial repair saved. Check status."));
}
