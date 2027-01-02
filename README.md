# Linear Raid Time

By MrBox15. For SPT 5.0.x. MIT license.

One time of day that you live through, instead of picking between two.

- The menu shows a single time, and it stands still while you are in the menu.
- In raid the clock runs at 4x (the game's default is 7x).
- When the raid ends, the time you spent in raid is kept and 2 hours are added.
- The time is saved, so it survives a restart.

Example: enter at 13:00, play 20 minutes, leave at 14:20. The next raid is at 16:20.

A transit keeps the time spent, but the 2 hours are only added when you really leave the raid.

Short raids can be left out with `soloMinimumRaidMinutes`, see the settings. They keep the time you spent, but add no hours.

A transit to Factory leads to night Factory between 21:30 and 06:00, and to day Factory the rest of the time.

## Maps that are left alone
Factory, The Lab, The Labyrinth, Icebreaker, Terminal and the tutorial.
They look and play as without the mod. Time stands still there: what you play does not count.
Extracting or dying adds the 2 hours, a transit out adds nothing.

If another mod, such as SVM, adds The Labyrinth to the map selection, it shows a single time as well.

## With Fika
Fika is optional, without it none of this is used. Everyone needs the `BepInEx` part of the mod, the `SPT_Runtime` part goes on the server.

- The server has one clock for everyone. It only changes in the menu, never during a raid.
- The first player who dies or extracts moves the clock: the time of the raid is kept and 2 hours are added.
- Anyone who was already in raid at that moment does not move it again.
- A raid under 10 minutes keeps the time spent, but adds no hours. Transits and spectating count as part of the raid.
- Scav raids do not move the clock. Neither does a crash, a lost connection or leaving through the menu.
- Joining late or reconnecting gives you the time of the raid as it is now.
- After a transit the next map goes on with the raid's own time. A group always goes to the same Factory, day or night.
- The clock and the speed of this mod replace the time settings of Fika.

## With Forecaster
Forecaster is optional as well. With it installed, the forecast and the radar follow the clock of this mod:
the forecast is for the time in the menu, and the raid gets the weather it showed. Nothing has to be set up.
A map you add to `untouchedMaps` yourself keeps Forecaster's own time in raid, so the forecast can be wrong there.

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
| `hoursAddedAfterRaid` | `2` | Hours added when you leave a raid, from 0 to 100 |
| `soloMinimumRaidMinutes` | `0` | Without Fika: how many real minutes a raid has to last to add the hours, `0` for every raid |
| `nightFactoryFrom` | `"21:30"` | When night Factory starts, for transits and `factoryOnlyOneTime` |
| `nightFactoryUntil` | `"06:00"` | When day Factory starts again |
| `factoryOnlyOneTime` | `false` | Set to `true` to show only one time for Factory in the menu: 03:28 at night, 15:28 the rest of the day |
| `untouchedMaps` | Factory, The Lab, ... | Maps with their own fixed time |

The settings in the `fika` section are only used with Fika. Only the `config.json` of the server counts.

| Setting | Default | What it does |
|---|---|---|
| `minimumRaidMinutes` | `10` | How many real minutes a raid has to last to add the hours, `0` for every raid |
| `ignoreScavRaids` | `true` | Set to `false` to let scav raids move the clock as well |

Use a dot for decimals, like `2.5`.

`config.json` appears the first time the server starts with the mod. Delete it to get a new one with the default settings.
The first raid starts at 08:00.

Updating the mod keeps your settings and your time, new settings are added to the file.

## Limits
- All profiles on a server share one clock.
- If the game crashes during a raid, that raid does not move the clock.


