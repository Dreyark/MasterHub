# MasterHub for AI assistants (MCP)

`masterhub-cli.exe --mcp` is a [Model Context Protocol](https://modelcontextprotocol.io) server over stdio. It lets an assistant such as Claude design your deck: read profiles, change keys, set the lights. It needs the MasterHub app to be running; it only talks to the app's local API and never touches the deck or the profile files itself.

## Connect

The easiest way is **Settings → Claude** in the app: it adds the server to Claude Desktop (the old file is kept as `*.masterhub-backup`, a file that is not valid JSON is never overwritten) and shows the command for Claude Code. By hand:

Claude Code:

```
claude mcp add masterhub -- "C:\Program Files\MasterHub\masterhub-cli.exe" --mcp
```

Claude Desktop (`claude_desktop_config.json`; keep a copy of the file first):

```json
{
  "mcpServers": {
    "masterhub": { "command": "C:\\Program Files\\MasterHub\\masterhub-cli.exe", "args": ["--mcp"] }
  }
}
```

`masterhub-cli.exe` sits next to `MasterHub.exe`. The server reads the port and token of the running app again for **every call**, so restarting the app does not break the connection.

## Tools

| Tool | What it does |
| :-- | :-- |
| `design_guide` | The hardware facts and rules (also the resource `masterhub://design-guide`). Read first. |
| `list_modules` | Which modules are connected. |
| `list_actions` | The actions a key can run, with the limits an assistant has for each (`search` narrows it). |
| `list_profiles`, `get_profile` | See what exists. Credentials are never included. |
| `activate_profile` | Put a profile on the deck. |
| `create_profile` | A new empty profile. |
| `add_page`, `delete_page` | Up to 20 pages. Page 1 is never removed; without "more power" only an empty page can be. A backup is taken first. |
| `list_apps` | Installed programs and games (`games_only` for games), for keys that open them. |
| `list_icons` | Finds icons of the built-in library (2,300+ line icons) by English words, for `icon`. |
| `add_image` | A picture for a key from SVG text or a base64 PNG/JPEG. Returns an id to give as `image` to `preview_key` and `set_control`. |
| `add_animation` | A looping animation from 2–60 frames, 1–10 frames a second, 12 seconds at most. Returns an id in the same way. |
| `preview_key` | The picture of a key as the deck would show it (72×72 PNG), without saving anything. Same fields and the same checks as `set_control`. |
| `set_control`, `clear_control` | Change or empty a key (`keys.0` … `keys.14`, optional `:hold` / `:double`, optional `page`), a fader (`faders.0`–`4`), a roller, a knob or the dial (turn job; click as `:press` / `:hold` / `:double`; `color`, `brightness`). All or nothing; the app takes a backup first. |
| `set_lights` | `profile`, `off`, `color` or `rainbow`, until another profile is applied. |
| `set_scene` | The living deck: a moving scene (`aurora`, `rain`, `snow`, `fireflies`, `embers`, `waves`, `stars`) behind the keys of one `page` or of the whole profile, with `color`, `speed`, `density`, `ripples`, `lights_follow`, `follows_load` (speed by processor load) and `follows_cover` (colour of the album cover); `preset` names a scene the user saved and stands in for `kind`; `clear` takes it off and the page's wallpaper comes back. Saved in the profile, after a backup. |
| `read_controls` | The fader positions (0–100) and the keys held right now. |
| `notify` | A short message on the dial (1–60 s); the base's edge breathes in the colour. |
| `show_status` | A message that stays on the dial until `clear` is asked for. |
| `ask_physical` | A question on the dial with 1–5 answers on the bottom row of keys; waits and returns the answer. While it waits the keys answer instead of doing their job, and a press of the dial dismisses it. |

**Key style.** `set_control` and `preview_key` take `style`, an object: `background` (`flat`, `gradient`, `glass`, `outline`), `pattern` (`none`, `dots`, `stripes`, `grid`, `checks`), `frame` (`#rrggbb` or `none`), `badge` (up to 3 characters, `""` takes it off), `badge_color`, `motion` (`none`, `pulse`, `shine`, `glow`; a preview is a still picture), `effect` (`none`, `film`, `glitch`, `neon`) and `mirror`. What is left out stays as it is. Over HTTP the same object is `style` of a control, with `badgeColor` instead of `badge_color`.

**Screen of the dial.** `set_control` on `dial` takes `face` (`image`, `clock`, `live_value`), `show_timers`, and `live_value`, an object: `source` (`weather` with `city`, `home_assistant` with `entity_id`, `mouse_battery`, `twitch_viewers` / `kick_viewers` / `youtube_viewers` with `channel` (left out = the user's own; on YouTube the one in the settings), `obs` with `obs_stat` (`dropped_frames`, `bitrate`, `stream_time`, `record_time`, `fps`, `cpu`, `free_space`; the value comes with its unit), `computer` with `pc_stat` (`cpu_load`, `cpu_temperature`, `gpu_load`, `gpu_temperature`, `memory_load`, `memory_used`, `download`, `upload`, `disk_read`, `disk_write`, `drive_used`, `drive_free`, `fps`; the two for a drive take a `drive` such as `D:`; may be read every second, drives every 10), `web_address` with `url` and an optional `json_path`, `calendar_next` with `url`), `refresh_seconds`, `before`, `after`, `decimals`, `maximum` (where the ring is full), `warn_at`, `alert_at` and `worse` (`higher` or `lower`). It replaces the value before as a whole. An assistant may name an address or a calendar only with "more power"; the output of a command and stored tokens can only be set up in the Studio. Over HTTP the fields are `face`, `showTimers` and `liveValue` with `entityId`, `obsStat` (`droppedFrames`, …), `pcStat` (`cpuLoad`, …), `drive`, `jsonPath`, `refreshSeconds`, `warnAt`, `alertAt`, and the names are `liveValue`, `homeAssistant`, `mouseBattery`, `twitchViewers`, `kickViewers`, `youTubeViewers`, `obs`, `computer`, `webAddress`, `calendarNext`.

`live_value` also goes on a key: `set_control` (or `preview_key`) on `keys.N` without `action`, with a `title` that says what the value is. `maximum` only matters on the dial, and `caption` (up to 24 characters under the value) is accepted there only.

`more_faces` gives the dial up to 5 more screens, each `{ "face": …, "live_value": … }`; the turn action `DialFaces` goes through them and round again. The list replaces the one before, `[]` removes it. When a turn of the dial already does something else, the answer warns that the screens are not reached. Over HTTP the field is `moreFaces`.

**Rules.** `rules` says how a key looks while something holds, a list of up to 8: `when` (`cpu_above`, `ram_above`, `gpu_above`, `cpu_temp_above`, `gpu_temp_above` with `above`; `app_in_front` with `app`; `time_between` with `time`, `HH:MM-HH:MM`; `music_playing`, `mic_muted`, `master_muted`, `status_waiting`, `status_working`, `status_done`, `status_error`) and what changes: `background`, `text_color`, `title`, `subtitle`. Rules lie on top of each other and a later one wins. The list replaces the one before, `[]` removes it. Knobs and the dial take rules too, with `background` only. Over HTTP the names are `cpuAbove`, `appInFront` … and the fields `backgroundColorHex` and `textColorHex`.

**Timers.** `timer` goes with the action `TimerCountdown` (`seconds`), `TimerPomodoro` (`work_minutes`, `break_minutes`, `long_break_minutes`, `rounds`, `auto_start`) or `TimerStopwatch`, and takes `ring`, `clock` and (not a stopwatch) `blink`. What is left out stays as it is. The end sound is a file on the PC and can only be picked in the Studio. Over HTTP: `workMinutes`, `autoStart` and so on.

**Icons.** `set_control` and `preview_key` take `icon`: `lucide:<name>` (from `list_icons`), `emoji:<one emoji or symbol>`, or `none` to take it off. `icon_color` (`#rrggbb`) tints it; without it the icon takes the colour of the key's text, and an emoji keeps its own colours. Flags, skin tones and joined emojis are refused. Over HTTP the fields are `icon` and `iconColor` of a control.

**Living deck over HTTP.** `POST /api/profiles/{id}/scene` with `kind`, `color` (`#rrggbb` or `none` for the scene's own), `speed` and `density` (25–400 percent), `ripples`, `lightsFollow`, `followsLoad`, `followsCover`, `preset` (a scene saved in the app, instead of `kind`), `page` (from 1; left out = every page), or `clear: true`. What is left out stays as it is; without `kind` or `preset` only the pages that show a scene already are changed. The answer says how many `pages` were changed.

**Mixer faders.** The fader targets `ObsSource` and `StreamlabsSource` take the name of an audio source as `parameter`. `DiscordMicVolume`, `DiscordVolume` (what the user hears) and `SpotifyVolume` (the device Spotify plays on) take none; they are turn jobs too.

**Pictures.** An assistant cannot point a key at a file on your disk: it can only send the drawing itself, which MasterHub draws again and stores in `%APPDATA%\MasterHub\images\assistant` (500 files or 50 MB at most). SVG may not contain `DOCTYPE` or `ENTITY` declarations, and links to files or the web are not followed. `"image": "none"` takes the picture off a key.

## Only the deck: `--mcp-deck`

On a deck without a dial they are shown on the keys: `notify` across the whole deck, `show_status` on the top row, the question of `ask_physical` above its answers. A press on such a key closes the message or dismisses the question.

`masterhub-cli.exe --mcp-deck` offers `list_modules`, `read_controls`, `notify`, `show_status` and `ask_physical` and nothing that changes your configuration. It is the one to add to a project whose assistant should be able to reach you at the deck.

```
claude mcp add masterhub-deck -- "C:\Program Files\MasterHub\masterhub-cli.exe" --mcp-deck
```

There is **no tool that reaches the hardware directly**.

## Limits (enforced by the app, not by a prompt)

Every request of the MCP server is marked as coming from an assistant, and the app applies these rules to it. A refusal says why and what would be accepted, so the model can retry:

- no `HomeAssistantCallService` (use `HomeAssistantToggle`, `HomeAssistantTurnOn`, `HomeAssistantTurnOff` with an entity id);
- no scripts, installers or shells (`.bat`, `.ps1`, `.vbs`, `.msi`, `cmd`, `powershell` …) as the target of `OpenApplication` / `OpenFile`;
- anything that closes, quits, deletes or shuts down (`SystemShutdown`, `SystemRestart`, `SystemSleep`, `JetKvmPowerLong`, `JetKvmReset`, `CloseApplication`, shortcuts like Alt+F4 or Ctrl+W) only on a **hold** (`keys.N:hold`), never on a plain press.

The first two can be lifted by **you**, by starting the server with the environment variable `MASTERHUB_MCP_MORE_POWER=1` ("more power"). The hold rule is never lifted. The model cannot set the variable.

The same command-line client (`masterhub-cli key …`) and the plain local API are **not** limited this way: they are your own scripts.
