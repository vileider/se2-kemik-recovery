# SE2 Mission Recovery

An AMP console plugin for a Y51 dedicated Space Engineers 2 world. An operator can open a station, make a contract available, or record one mission as completed for everyone. The plugin reads the targets from the loaded world.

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
| `completer list [text]` | Lists generated contracts and shared scenario objectives. An optional filter searches English and Polish names, identifiers and aliases. |
| `completer <mission name> status` | Shows completion counts and relevant HUD objective states for one target. |
| `completer <mission name> all` | Records one contract as completed for every saved player, including offline players, or completes one active shared scenario objective. Verifies the result and requests a durable save. |
| `completer mission <number> all` | Selects a contract by its listed world-specific ID when titles overlap. A shared objective can be selected with its listed `objective <id>` key. |

Enter one target per command in the SE2 instance console. To complete the flight shown on a Polish HUD, enter `completer Dostań się do Vallation Station all`. Another example is `completer Bulk Delivery - Cobalt and Copper status`. Quotes around a multi-word name are optional. An ambiguous title prints the matching IDs before any change. The shorter `complete vallation all` and `complete vallation status` commands remain supported.

A completion is an administrative correction to the world's contract history and active HUD objectives. It grants no credits or items and does not replay the mission's scripted events. Repeatable contracts have no permanent completion. The console prints `verified and saved` after the game confirms the save. Repeating the command retains a single completion entry. For Vallation the plugin also identifies the separate shared arrival objective by its game identifiers.

The station command uses the game's sector transition and discovery methods, then reports the number of identities with jump discovery and the result of the save. Opening a previously closed sector can trigger its normal first-stage events.

`completer <name> status` reports how many players have different saved and live entries for the selected mission. With `all`, the plugin removes stale or duplicate entries for that mission and checks both copies for every player before completing the shared HUD objective.

Mission availability is a per-world override enforced by the server while this plugin is loaded. It is stored in `mission-recovery.json` alongside the world's files. Keep it with the world when copying a save. The override matches both the contract instance ID and its definition. A player who has already collected that contract's reward retains their completion history.

## Build

Target SE2 4.0.0.3169, Y51 SE2 Online 0.18.5 and its Harmony 2.4.2 assembly. With the .NET SDK installed, pass the game's assembly directory and the path to Y51's Harmony DLL.

```sh
dotnet build -c Release -p:SE2Bin="/path/to/Game2" -p:HarmonyPath="/path/to/0Harmony.dll"
```
