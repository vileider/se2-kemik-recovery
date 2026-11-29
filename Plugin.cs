using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using Keen.Game2;
using Keen.VRage.Core.Game.Systems;
using Keen.VRage.Core.Plugins;
using Keen.VRage.Core.Project;

namespace KemikRecovery;

public sealed class Plugin : IPlugin, IDisposable
{
    private readonly PluginHost host;
    private readonly Harmony harmony = new("se2.kemik-recovery");
    private static MethodInfo forward;
    internal static Action<Action<bool>> Save;
    private static Action<string> write = Console.WriteLine;
    private bool installed;

    public Plugin(PluginHost host)
    {
        this.host = host;
        if (host.Args.Contains("-y51headless", StringComparer.OrdinalIgnoreCase))
            host.OnBeforeProjectsLoaded += Install;
    }

    private void Install(List<VRageProject> projects)
    {
        if (installed) return;
        try
        {
            var log = AccessTools.TypeByName("Y51_SE2Online.GameLog");
            write = AccessTools.Method(log, "Info").CreateDelegate<Action<string>>(AccessTools.Field(log, "Instance").GetValue(null));
            var runtime = AccessTools.TypeByName("Y51_SE2Online.Dedicated.DedicatedRuntime");
            forward = AccessTools.Method(runtime, "RunCommand") ?? throw new MissingMethodException("RunCommand");
            Save = AccessTools.Method(runtime, "SaveNow").CreateDelegate<Action<Action<bool>>>();
            Missions.Install(harmony, runtime);
            harmony.Patch(AccessTools.Method(runtime, "CheckCommand"), transpiler: new HarmonyMethod(typeof(Plugin), nameof(LocalCommands)));
            installed = true;
            Log("Ready. Use unlock list, unlock <station or mission>, or complete vallation status.");
        }
        catch (Exception ex)
        {
            harmony.UnpatchAll(harmony.Id);
            Log("Disabled for this build: " + ex.GetBaseException().Message);
        }
    }

    private static IEnumerable<CodeInstruction> LocalCommands(IEnumerable<CodeInstruction> instructions)
    {
        var code = instructions.ToList();
        var call = code.Single(i => i.Calls(forward));
        call.operand = AccessTools.Method(typeof(Plugin), nameof(Dispatch));
        return code;
    }

    private static void Dispatch(GameAppComponent app, string command)
    {
        var words = command.Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
        bool vallation = words.Length >= 2 && words[0].Equals("complete", StringComparison.OrdinalIgnoreCase)
            && words[1].Equals("vallation", StringComparison.OrdinalIgnoreCase);
        if (!vallation && (words.Length == 0 || !words[0].Equals("unlock", StringComparison.OrdinalIgnoreCase)))
        {
            forward.Invoke(null, BindingFlags.DoNotWrapExceptions, null, new object[] { app, command }, null);
            return;
        }
        try
        {
            if (!vallation) Recovery.Run(app.ServerSession, string.Join(" ", words.Skip(1)));
            else if (words.Length == 3 && words[2].Equals("all", StringComparison.OrdinalIgnoreCase)) Vallation.Run(app.ServerSession, true);
            else if (words.Length == 3 && words[2].Equals("status", StringComparison.OrdinalIgnoreCase)) Vallation.Run(app.ServerSession, false);
            else Log("Use complete vallation status or complete vallation all.");
        }
        catch (Exception ex)
        {
            Log("Command did not finish: " + ex.GetBaseException().Message);
        }
    }

    internal static void Log(string message) => write("Mission Recovery: " + message);

    public void Dispose()
    {
        host.OnBeforeProjectsLoaded -= Install;
        if (installed) harmony.UnpatchAll(harmony.Id);
    }
}
