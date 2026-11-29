using System;
using System.Collections.Generic;
using System.Linq;
using Keen.Game2.Simulation.GameSystems.Colonization;
using Keen.Game2.Simulation.GameSystems.Discoveries;
using Keen.Game2.Simulation.GameSystems.Encounters;
using Keen.Game2.Simulation.GameSystems.FastTravel;
using Keen.VRage.Core.Game.Data;
using Keen.VRage.Core.Game.Systems;
using Keen.VRage.DCS.Components;
using Keen.VRage.Library.Localization;
using Keen.VRage.Multiplayer;

namespace KemikRecovery;

internal static class Recovery
{
    private sealed record Target(string Label, string Key, string Alias, Action<bool> Apply);
    private const DiscoveryState JumpThreshold = DiscoveryState.NameAndLocationKnown;
    private static bool Same(string left, string right) => string.Equals(left, right, StringComparison.OrdinalIgnoreCase);

    internal static void Run(Session session, string query)
    {
        if (session == null) throw new InvalidOperationException("World is not loaded.");
        if (query.Length == 0) { Plugin.Log("Use unlock list or unlock <station name, mission title or listed ID>."); return; }
        var targets = new List<Target>();
        var components = session.SessionComponents;
        var sectors = components.Get<SectorsSessionComponent>();
        var travel = components.Get<FastTravelSessionComponent>();
        foreach (var field in travel.Fields)
        {
            var station = field;
            var capitals = sectors.Sectors.Where(s => Same(s.CapitalFastTravelFieldName, station.Name)).ToArray();
            var sector = capitals.Length == 1 ? capitals[0] : sectors.TryGetSectorAt(station.Entity.Data.GetWorldTransform().Position);
            var alias = capitals.Length == 1 ? sector.Name + " Station" : station.Name;
            targets.Add(new Target(station.Name, "station " + station.Name, alias, apply => Station(session, station, sector, apply)));
        }
        var contracts = components.Get<ContractSessionComponent>();
        foreach (var id in contracts.GetContractIds())
        {
            var data = contracts.GetContractData(id);
            string label = data.Definition.Title.ToString();
            try { label = data.Definition.Title.EvaluateText() ?? label; } catch (InvalidOperationException) { }
            targets.Add(new Target(label, "mission " + id, data.Definition.DebugNameShort, apply => Missions.Open(contracts, id, apply)));
        }
        if (Same(query, "list") || query.StartsWith("list ", StringComparison.OrdinalIgnoreCase))
        {
            string filter = query.Length > 4 ? query[4..].Trim() : "";
            var rows = targets.Where(t => new[] {t.Key, t.Label, t.Alias}.Any(s => s?.Contains(filter, StringComparison.OrdinalIgnoreCase) == true))
                .OrderBy(t => t.Key, StringComparer.OrdinalIgnoreCase).ToArray();
            foreach (var t in rows) Plugin.Log($"{t.Key} | {t.Label} | {t.Alias}");
            Plugin.Log($"{rows.Length} matching targets.");
            return;
        }
        bool status = query.StartsWith("status ", StringComparison.OrdinalIgnoreCase);
        if (status) query = query[7..].Trim();
        var hits = targets.Where(t => Same(t.Key, query) || Same(t.Label, query) || Same(t.Alias, query)).ToArray();
        if (hits.Length != 1)
        {
            Plugin.Log(hits.Length == 0 ? "Target not found. Use unlock list <part of name>." :
                "Ambiguous target. Choose one: " + string.Join(", ", hits.Select(h => h.Key)));
            return;
        }
        hits[0].Apply(!status);
    }

    private static void Station(Session session, FastTravelFieldComponent field, SectorComponent sector, bool apply)
    {
        if (sector == null) throw new InvalidOperationException($"No sector could be identified for {field.Name}.");
        var components = session.SessionComponents;
        var storage = components.Components.OfType<HostColonizationProgressStorageSessionComponent>().SingleOrDefault()
            ?? throw new InvalidOperationException("World does not use shared host colonization.");
        var progress = storage._server;
        var ids = storage._identities.GetPlayerIdentityIds().ToArray();
        var owner = storage._host;
        if (!owner.IsValid() || !ids.Contains(owner)) throw new InvalidOperationException("World progression owner is not ready.");
        var travel = components.Get<FastTravelSessionComponent>() as FastTravelServerSessionComponent
            ?? throw new InvalidOperationException("Server travel component is unavailable.");
        var discoveries = travel._discoveries;
        var stages = storage._sectors.Definition.Stages;
        if (stages.Length < 2) throw new InvalidOperationException("Initial sector stages are missing.");
        SectorColonizationProgressModel Read() => progress.GetProgressFor(owner, sector);
        var model = Read();
        if (!discoveries._providerEntities.TryGetValue(field, out var entity))
            throw new InvalidOperationException("Station is not registered as a travel discovery.");
        int Known() => ids.Count(id => discoveries._perPlayerData.GetPerPlayerData<DiscoveriesPlayerDataServer>(id)
            ._discoveryStates.TryGetValue(entity, out var state) && state >= JumpThreshold);
        Plugin.Log($"{field.Name} in {sector.Name}: sector={model.State}, jump discovery={Known()}/{ids.Length}.");
        if (!apply) return;
        // The game normally creates these transient records when a client joins. Prepare offline players too.
        foreach (var id in ids)
        {
            var data = discoveries._perPlayerData.GetPerPlayerData<DiscoveriesPlayerDataServer>(id);
            if (!data._discoveries.ContainsKey(entity))
                discoveries.AddOrUpdateDiscoverableForPlayer(storage._identities.TryGetClientFromIdentity(id) ?? ClientId.Server, data, entity, field);
        }
        if (model.State == SectorColonizationState.Locked) storage.UnlockSector(owner, sector);
        model = Read();
        if (model.State == SectorColonizationState.Locked) throw new InvalidOperationException("The game still reports this sector locked.");
        if (model.Stage == null || model.Stage == stages[0]) progress.IncreaseStage(owner, sector, stages[1]);
        foreach (var id in ids)
            if (discoveries.GetDiscoveryStateFor(id, field) < JumpThreshold)
            {
                if (discoveries.TryIncreaseDiscoveryState(id, field, JumpThreshold)) continue;
                // An explicitly selected station may normally require a later sector stage.
                // Reveal only this field using the same record and notifications as the native discovery method.
                var data = discoveries._perPlayerData.GetPerPlayerData<DiscoveriesPlayerDataServer>(id);
                data.SetDiscoveryState(entity, JumpThreshold);
                discoveries.OnDiscoveryStateChanged(id, field, JumpThreshold);
                discoveries.NotifyClientOfDiscoveryStateChange(id, data.GetDiscovery(entity));
            }
        int known = Known();
        model = Read();
        bool ready = known == ids.Length && model.State != SectorColonizationState.Locked && model.Stage != null && model.Stage != stages[0];
        Plugin.Log($"{field.Name}: sector={model.State}, jump discovery={known}/{ids.Length}.");
        Plugin.Save(ok => Plugin.Log(!ok ? "World save unconfirmed. Repeat the command after the current save."
            : ready ? $"{field.Name}: ready. World saved." : $"{field.Name}: partial recovery saved."));
    }
}
