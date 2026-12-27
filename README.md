# Linear Raid Time

By MrBox15. For SPT 5.0.x. MIT license.

One time of day that you live through, instead of picking between two.

- The menu shows a single time, and it stands still while you are in the menu.
- In raid the clock runs at 4x (the game's default is 7x).
- When the raid ends, the time you spent in raid is kept and 2 hours are added.
- The time is saved, so it survives a restart.

Example: enter at 13:00, play 20 minutes, leave at 14:20. The next raid is at 16:20.

A transit keeps the time spent, but the 2 hours are only added when you really leave the raid.

A transit to Factory leads to night Factory between 21:30 and 06:00, and to day Factory the rest of the time.

## Maps that are left alone
Factory, The Lab, The Labyrinth, Icebreaker, Terminal and the tutorial.
They look and play as without the mod. Time stands still there: what you play does not count.
Extracting or dying adds the 2 hours, a transit out adds nothing.

If another mod, such as SVM, adds The Labyrinth to the map selection, it shows a single time as well.

## Install
Extract the release zip into your SPT folder. Both parts are needed:
- `SPT_Runtime/user/mods/LinearRaidTime`
- `BepInEx/plugins/LinearRaidTime`

## Settings
Close the server first, then edit `SPT_Runtime/user/mods/LinearRaidTime/config.json`:

| Setting | Default | What it does |
|---|---|---|
| `clocktime` | `"08:00:00"` | The current time, saved here after each raid |
| `debug` | `false` | Shows the new time in the server window after each raid |
| `raidSpeed` | `4` | How fast time runs in raid, up to 100 |
| `hoursAddedAfterRaid` | `2` | Hours added when you leave a raid |
| `nightFactoryFrom` | `"21:30"` | When night Factory starts, for transits and `factoryOnlyOneTime` |
| `nightFactoryUntil` | `"06:00"` | When day Factory starts again |
| `factoryOnlyOneTime` | `false` | Set to `true` to show only one time for Factory in the menu: 03:28 at night, 15:28 the rest of the day |
| `untouchedMaps` | Factory, The Lab, ... | Maps with their own fixed time |

Use a dot for decimals, like `2.5`.

`config.json` appears the first time the server starts with the mod. Delete it to get a new one with the default settings.
The first raid starts at 08:00.

Updating the mod keeps your settings and your time, new settings are added to the file.

## Limits
- Made for solo play, Fika is not supported.
- All profiles on a server share one clock.
- If the game crashes during a raid, that raid does not move the clock.

## Build
Install the .NET 10 SDK and run `build.bat`. It makes the release zip.
