using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using HarmonyLib;
using Keen.Game2;
using Keen.Game2.Game.SessionComponents;
using Keen.Game2.Simulation.GameSystems.Contracts;
using Keen.Game2.Simulation.GameSystems.Encounters;
using Keen.Game2.Simulation.GameSystems.Ownership;
using Keen.VRage.DCS.Components;

namespace KemikRecovery;

internal static class Missions
{
    private static Func<GameAppComponent> app;
    private static Func<string> savesFolder;
    private static string loadedPath;
    private static ContractSessionComponent loadedContracts;
    private static HashSet<string> opened = new(StringComparer.Ordinal);
    private static string lastReadError;

    internal static void Install(Harmony harmony, Type runtime)
    {
        app = AccessTools.PropertyGetter(AccessTools.TypeByName("Y51_SE2Online.MpPlugin"), "App").CreateDelegate<Func<GameAppComponent>>();
        savesFolder = AccessTools.Method(runtime, "SavesFolder").CreateDelegate<Func<string>>();
        var conditions = AccessTools.Method(typeof(ContractSessionComponent), "GetUnlockConditions",
            new[] { typeof(IdentityId), typeof(ContractId), typeof(ContractUnlockConditions).MakeByRefType() });
        harmony.Patch(conditions, postfix: new HarmonyMethod(typeof(Missions), nameof(ApplyOverride)));
    }

    // Store overrides with their world. Match both the instance ID and its definition in case a save reuses an ID.
    private static string Fingerprint(ContractSessionComponent contracts, ContractId id) => $"{id}/{contracts.GetContractData(id).Definition.Guid:D}";

    private static string SaveDirectory()
    {
        var world = app()?.Server?.Entity.Get<WorldSessionComponent>();
        var id = world?.SaveContainerId?.ToString();
        if (string.IsNullOrWhiteSpace(id) || Path.GetFileName(id) != id || id is "." or "..") return null;
        return Path.Combine(savesFolder(), id);
    }

    private static void Load(string directory, ContractSessionComponent contracts)
    {
        var path = Path.Combine(directory, "mission-recovery.json");
        if (path == loadedPath && ReferenceEquals(loadedContracts, contracts)) return;
        var data = File.Exists(path) ? JsonSerializer.Deserialize<HashSet<string>>(File.ReadAllText(path))
            ?? throw new InvalidDataException("Empty mission recovery data.") : new HashSet<string>();
        opened = data;
        loadedPath = path;
        loadedContracts = contracts;
    }

    internal static void Open(ContractSessionComponent contracts, ContractId id, bool apply)
    {
        var directory = SaveDirectory() ?? throw new InvalidOperationException("Save the loaded world once, then retry.");
        if (!Directory.Exists(directory)) throw new InvalidOperationException("Active save directory is unavailable.");
        Load(directory, contracts);
        string key = Fingerprint(contracts, id);
        if (apply && !opened.Contains(key))
        {
            var updated = new HashSet<string>(opened) { key };
            var temp = loadedPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllText(temp, JsonSerializer.Serialize(updated.OrderBy(x => x, StringComparer.Ordinal)));
                File.Move(temp, loadedPath, true);
            }
            finally { if (File.Exists(temp)) File.Delete(temp); }
            opened = updated;
        }
        var players = contracts._identities.GetPlayerIdentityIds().ToArray();
        var available = players.Count(p => !contracts.IsLocked(p, id));
        Plugin.Log($"Mission {id}: override={opened.Contains(key)}, unlocked requirement checks={available}/{players.Length}." + (apply ? " Reopen the contract terminal." : ""));
    }

    private static void ApplyOverride(ContractSessionComponent __instance, ContractId __1, ref ContractUnlockConditions __2)
    {
        try
        {
            if (!ReferenceEquals(__instance, loadedContracts))
            {
                var directory = SaveDirectory();
                if (directory == null) return;
                Load(directory, __instance);
            }
            if (opened.Count == 0 || !opened.Contains(Fingerprint(__instance, __1))) return;
            __2.RequiredStage = null;
            __2.RequiredContracts?.Clear();
            __2.RequiredAdditionalContracts = 0;
        }
        catch (Exception ex)
        {
            if (lastReadError == ex.Message) return;
            lastReadError = ex.Message;
            Plugin.Log("Could not apply mission unlock: " + ex.Message);
        }
    }
}
