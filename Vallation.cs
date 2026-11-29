using System;
using System.Linq;
using HarmonyLib;
using Keen.Game2.Simulation.GameSystems.Contracts;
using Keen.Game2.Simulation.GameSystems.Encounters;
using Keen.Game2.Simulation.GameSystems.Missions;
using Keen.Game2.Simulation.GameSystems.Missions.Objectives.Core;
using Keen.VRage.Core.Game.Systems;
using Keen.VRage.DCS.Components;

namespace KemikRecovery;

internal static class Vallation
{
    private static readonly Guid Flight = new("0995fa53-5d31-45b2-924f-c6b407565866");

    internal static void Run(Session session, bool apply)
    {
        if (session == null) throw new InvalidOperationException("World is not loaded.");
        var contracts = session.SessionComponents.Get<ContractSessionComponent>();
        var ids = contracts.GetContractIds().Where(id => contracts.GetContractData(id).Definition.Guid == Flight).ToArray();
        if (ids.Length != 1 || contracts.GetContractData(ids[0]).Endless)
            throw new InvalidOperationException("Expected one generated Vallation flight contract.");
        var id = ids[0];
        var mission = session.SessionComponents.Get<MissionSessionComponent>();
        var arrival = mission.TryGetObjective("VallationStation");
        if (arrival == null || (string)arrival.Title.TextId != "FTUEObj7aTitle" || (string)arrival.Description.TextId != "FTUEObj7aDesc")
            throw new InvalidOperationException("The Vallation tutorial objective was not identified in this world.");
        var storage = contracts._storage as HostContractStorageSessionComponent
            ?? throw new InvalidOperationException("Host contract storage is unavailable.");
        var players = contracts._identities.GetPlayerIdentityIds().Distinct().ToArray();
        if (players.Length == 0) throw new InvalidOperationException("World identities are not loaded.");
        int Completed() => players.Count(p => storage.GetPlayerData(p).CompletedContracts.Contains(id)
            && contracts.GetContractsStateFor(p).CompletedContracts.Contains(id));
        Plugin.Log($"Vallation flight {id}: completed={Completed()}/{players.Length}, tutorial={arrival.State}.");
        if (!apply) return;

        var mode = AccessTools.PropertyGetter(AccessTools.TypeByName("Y51_SE2Online.SyncEngine.HostWorld"), "HostContracts")
            ?.Invoke(null, null)?.ToString();
        if (mode is not ("Faction" or "Own")) throw new InvalidOperationException("This repair requires faction or individual contract storage.");
        if (arrival.State is not (MissionObjectiveState.Active or MissionObjectiveState.Completed))
            throw new InvalidOperationException("The arrival objective is neither active nor completed.");
        if (contracts._contractPendingRemoval.ContainsKey(id)) throw new InvalidOperationException("Flight contract is being removed.");
        foreach (var player in players)
        {
            var one = new[] { player };
            var model = contracts.GetContractsStateFor(player);
            if (model.FocusedContracts.Contains(id)) storage.RemoveFocused(one, id);
            if (model.AcceptedContracts.Contains(id)) storage.RemoveAccepted(one, id);
            if (model.FinishedContracts.Contains(id)) storage.RemoveFinished(one, id);
            if (model.FailedContracts.Any(f => f.Contract == id)) storage.RemoveFailed(one, id);
            if (!model.CompletedContracts.Contains(id)) storage.AddCompleted(one, id);
        }
        if (arrival.State == MissionObjectiveState.Active)
        {
            // Only repair the shared tutorial step. The campaign's global victory check
            // would also finish the entire mission when all critical objectives are complete.
            arrival.State = MissionObjectiveState.Completed;
            mission.NotifyObjectiveStateChanged(arrival);
        }
        int done = Completed();
        bool clean = players.All(p =>
        {
            var state = contracts.GetContractsStateFor(p);
            return !state.AcceptedContracts.Contains(id) && !state.FinishedContracts.Contains(id)
                && !state.FailedContracts.Any(f => f.Contract == id) && !state.FocusedContracts.Contains(id);
        });
        bool ready = done == players.Length && clean && arrival.State == MissionObjectiveState.Completed;
        Plugin.Log($"Vallation flight {id}: completed={done}/{players.Length}, tutorial={arrival.State}, verified={ready}.");
        Plugin.Save(ok => Plugin.Log(!ok ? "World save unconfirmed. Repeat complete vallation all after the current save."
            : ready ? "Vallation completion saved for all current players." : "Partial Vallation repair saved. Check complete vallation status."));
    }
}
