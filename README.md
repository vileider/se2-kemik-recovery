# SE2 Mission Recovery

An AMP console command for a Y51 dedicated Space Engineers 2 world. An operator can open one registered station or make one generated mission available to the players in the world. The plugin reads station and mission names from the running game.

## Install

In the existing SE2 instance, add `https://github.com/vileider/se2-kemik-recovery` to **Configuration → Space Engineers 2 → Dodatki → Mody Steam i pluginy GitHub**. Save the list, stop the game with its normal save, then start it. This uses the native GitHub add-on support in template v6. The console prints `Mission Recovery: Ready` when the commands are installed.

## Console

| Command | Effect |
| --- | --- |
| `unlock Kemik Station` | Opens the sector containing Kemik Station, reveals the station to existing player identities and requests a durable world save. |
| `unlock list` | Lists stations and generated contracts in the loaded world. |
| `unlock list <text>` | Filters names, aliases and command IDs. |
| `unlock status Kemik Station` | Reports the current sector and station discovery counts. The same syntax also checks a mission. |
| `unlock <exact mission title>` | Makes this mission available at its terminal. The players can accept it and play normally. |
| `unlock mission <number>` | Selects a single contract by the ID shown by the list. |
| `unlock station <name>` | Selects the station explicitly when names overlap. |
| `complete vallation status` | Reports how many saved player identities have the Vallation flight contract completed and the shared tutorial objective state. |
| `complete vallation all` | Repairs that single flight contract for every current world player, marks its tutorial arrival step completed and requests a durable world save. |

Enter one target per command. Reopen the station terminal or travel map after a change. An ambiguous title prints the matching command IDs. Contract numbers belong to the particular world. The game still handles contract acceptance, completion and rewards.

The explicit Vallation completion command requires faction or individual contract storage. It uses the flight definition and tutorial text identifiers to identify the objective regardless of its numeric contract ID. This administrative correction does not issue credits or items. It reports success after verifying the completion records and saving the world. Players already present in the save are included even while offline.

The station command uses the game's sector transition and discovery methods, then reports the number of identities with jump discovery and the result of the save. Opening a previously closed sector can trigger its normal first-stage events.

Mission availability is a per-world override enforced by the server while this plugin is loaded. It is stored in `mission-recovery.json` alongside the world's files. Keep it with the world when copying a save. The override matches both the contract instance ID and its definition. A player who has already collected that contract's reward retains their completion history.

## Build

Target SE2 4.0.0.3169, Y51 SE2 Online 0.18.5 and its Harmony 2.4.2 assembly. With the .NET SDK installed, pass the game's assembly directory and the path to Y51's Harmony DLL.

```sh
dotnet build -c Release -p:SE2Bin="/path/to/Game2" -p:HarmonyPath="/path/to/0Harmony.dll"
```
