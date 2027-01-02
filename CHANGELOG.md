# Changelog

All notable changes to MasterHub. Format: [Keep a Changelog](https://keepachangelog.com/en/1.1.0/).

## [Unreleased]

### Added
- Test copy: `MasterHub.Avalonia.exe --test-copy` starts a second MasterHub with a virtual deck (all six modules, the dial included) and its own data folder, next to the one you use. Your deck, profiles and autostart are left alone. `masterhub-cli virtual` presses, turns and slides on it and saves a picture of what it shows.
- The dial can show one live value (web address, weather, next calendar event, Home Assistant or a command) with a ring that fills up to a maximum and changes colour at your limits. Inspector of the dial → **Screen shows**.
- A key or the dial can show the battery of a wireless Razer mouse: live value → source **Battery of a Razer mouse**. It turns orange at 20 % and red at 10 % unless you set your own limits.
- The dial can show a clock with the date.
- A pressed key can light up for a moment in a lighter shade of its colour (Settings → General, off by default).
- The way back to an earlier version: the first start of a different version keeps your profiles and settings as a backup, and Settings → Updates says which backup to restore and opens the list of releases. The newest three of these backups are never pruned.
- A module that is plugged in but does not answer can be restarted from its banner or from the Diagnostics page, instead of being taken off the base. Windows restarts only that one USB device and asks for permission first; MasterHub never does it by itself.
- Diagnostics → Keys → **Check key positions** shows the same picture by turns as a whole and as 15 key pictures. If the lines move, wallpapers and the living deck are cut in the wrong places.
- What the dial shows can be set from outside: a clock, the weather, a Home Assistant entity, the battery of a mouse, a web address or a calendar, and the time left of a timer. `masterhub-cli dial clock`, `face` and `live_value` in the MCP tool `set_control`, `face` and `liveValue` in the local API. An AI assistant may name a web address or a calendar only with "more power".
- The dial can go through up to six screens when it is turned: its picture, a clock, and live values with a caption each. Inspector of the dial → **Add a screen**, or `more_faces` / `moreFaces` from outside. A knob or roller can turn them too (action **Screens of the dial**).
- A live value can be put on a key from outside: `masterhub-cli live 3 weather Gdynia --label Gdynia`, `live_value` in the MCP tools and `liveValue` in the local API, under the same limits as on the dial.
- Spotify: a key can put the song that plays on one of your playlists, or take it off. Give the playlist by name or link. If you signed in to Spotify with an earlier version, disconnect and sign in once more: this needs a new permission.
- Kick: sign in from the settings with your own Kick app. The sign-in renews itself, so there is no token to paste again.
- Kick keys: set the stream title, set the category, run an ad break. A key that fails says why (not live, ads not turned on, an ad already running…).
- Twitch keys: followers-only chat, with an optional number of minutes, and pushing the next planned ad back by 5 minutes. The second one needs a new permission: sign in to Twitch once more.
- The Slow Mode key of Twitch has a field for the number of seconds.
- Live values: the number of viewers on Twitch, Kick or YouTube, on a key or on the dial, of your own channel or another one. Limits, colours and the ring work as with any value; "offline" is shown while there is no stream. Also from outside: `masterhub-cli live 3 twitch-viewers`, `twitch_viewers` in the MCP tools.
- Live values: how OBS is doing, on a key or on the dial: dropped frames, bitrate, time on air, recording time, frames per second, the processor load of OBS and the free disk space for recordings. Dropped frames and disk space start with limits that colour the key. Also from outside: `masterhub-cli live 6 obs dropped-frames`, source `obs` with `obs_stat` in the MCP tools and `obsStat` in the local API.
- Live values: how this computer is doing, on a key or on the dial: load and temperature of the processor and the graphics card, memory, download and upload, reading and writing of the disks, how full a drive is and the frames per second of a game. The ring, the limits and the colours work as with any value, and it can be read every second. A processor temperature or a frame rate that this PC does not measure is shown as "–". Also from outside: `masterhub-cli live 7 pc cpu-load`, source `computer` with `pc_stat` in the MCP tools and `pcStat` in the local API.
- Twitch and Kick: the keys for a raid and for an ad break count down while one runs, with a ring and the time left. Twitch lets a raid wait 90 seconds: a second press on the same key takes it back. The key "Cancel raid" lights up while there is something to cancel.
- Names to choose from instead of typing them: next to a field for a scene, a source, a filter, a profile or a scene collection of OBS, a scene or a source of Streamlabs, a device of Home Assistant, a playlist of Spotify or a voice channel of Discord there is a button with a list and a search. It works for keys (also hold, double press and states), faders, knobs, rollers, the dial and live values. A key for a voice channel or a playlist link takes its readable name as title unless you gave it one.
- Home Assistant: a key that calls a service can name the device and settings, e.g. `light.turn_on light.desk {"brightness_pct": 40}`. Before, it could only call services that need neither.
- Home Assistant: a fader, a knob, a roller or the dial can set the volume of a media player, the position of a blind, the speed of a fan, the temperature of a thermostat or a number, not only the brightness of a light. A knob, a roller and the dial have a field for the device now. While a control moves, only the newest value is sent.
- Discord: a fader, a knob, a roller or the dial can set the volume of your microphone in Discord and the volume of what you hear there, without touching the levels in Windows. You need to be signed in under Settings → Discord. Discord takes back its own volume when MasterHub closes. From outside: `DiscordMicVolume`, `DiscordVolume`.
- Spotify: a fader, a knob, a roller or the dial can set the volume of the device Spotify plays on, also a phone or a speaker. Needs Spotify Premium. From outside: `SpotifyVolume`.
- Discord: a key that leaves the voice channel. It is lit while you are in one, and the key of a channel while you are in that channel, also when you joined in Discord itself.
- OBS: a key that turns the replay buffer on and off. The keys for muting a source, showing a source, a filter and pausing the recording now show whether they are on.
- YouTube has a card in the settings: your channel (used when a key names none), an optional API key (stored encrypted), and "Save and check", which says what YouTube answered.
- "When" rules and timers can be set from outside: `masterhub-cli when 3 cpu 90 --color #B3261E` and `masterhub-cli timer 2 countdown 10 --ring on`, `rules` and `timer` in the MCP tool `set_control` and in the local API. Rules also go on a knob or the dial.
- Diagnostics → **Sending pictures** measures on your deck how long pictures take, sent as before and with several parts at once. **Faster pictures** switches to the second way (off by default).
- Living deck: the speed can follow the load of the processor, and the colour can follow the album cover of what is playing. Both off by default.
- Living deck: save a scene as a preset of your own and use it on any page and profile, also from outside (`masterhub-cli scene --preset NAME`).
- Living deck: try a scene for 20 seconds. It puts itself away again unless you keep it.
- The living deck can be set from outside: `masterhub-cli scene`, the MCP tool `set_scene` and `POST /api/profiles/{id}/scene`, for one page or the whole profile.
- Keys can get an icon of the built-in library, or an emoji, from outside: `masterhub-cli key 3 --icon lucide:music`, `icon` in the MCP tools (`list_icons` finds the names) and in the local API.
- Timer keys: a clock face can stand in place of the title. The dial can show the time left while a timer runs. Both off by default.
- MasterHub has its own icon: on the program, its shortcuts, `.mhdeck` files and the installer.
- Image tab → **Effect**: an old film, a glitch or a neon tube over the whole key, also on a wallpaper or a living deck. From outside: `masterhub-cli key 3 --effect neon` and `effect` in the MCP tools and the local API.

### Security
- The JetKVM keys that force a server off or reset it now work like shutting down this PC: on the deck they need a hold of 1.5 s, a click in the window asks first. Before, one touch was enough. **If you have such a key, a short press no longer runs it**; the inspector of the key has a switch to run it on a single press again. An AI assistant may put them only on a hold. They can no longer be a state of a multi-state key; one that is already there asks first.
- The question before an import also names the keys that shut down, restart or suspend a computer, those of JetKVM, and those that call any service of Home Assistant. An imported profile can no longer switch off the hold before a shutdown: you decide that on your own PC.
- An AI assistant without "more power" could put a script on a key by writing its name another way ("run.bat.", "run" without the ending, `%ComSpec%`, a `file:` address) or by choosing a kind that was not on the list (Windows Terminal, Python, `.msix`, `.url` and others). These are refused now.

### Changed
- The search for modules, which runs every two seconds, no longer asks WMI. On the PC it was measured on, that question took about 115 ms each time; the one in its place takes under 1 ms.
- Log lines and module names in the diagnostics report are in English in every language.
- The banner about a module that does not answer goes away when the module answers or is taken off.
- The actions for the profiles in the memory of a Razer mouse are no longer offered: they never did anything. A key that still has one says so.
- A Razer mouse and a Wooting keyboard are looked for when a key first needs them, not at every start. The mouse is no longer asked for its battery every 30 seconds.

### Fixed
- Nothing is bound to a fader, a roller, a knob or the dial until you bind it. Before, a profile that said nothing about one of them left it with a built-in action (volume, scrolling, mute, play/pause) or with what the profile before had bound there.
- The key that switches the audio device shows which of its two devices Windows uses now, also after a start, a change of page or a change made in Windows itself. A switch that did not work marks the key and says why; before, nothing happened.
- Twitch: when a raid, its cancelling or an ad was refused while the chat was connected, MasterHub wrote a command into the chat, which Twitch has ignored since 2023, and the key said it had worked. It now shows the failure and the reason. A raid key without a channel says so too.
- Home Assistant: a key whose command did not work is marked and says why; before, nothing happened.
- Home Assistant and Voicemod: the inspector showed the first device, voice or sound of the list as chosen when the key had another one that is not in the list, or none. In that case the first one could not be picked either.
- Home Assistant: the light brightness on a knob, a roller or the dial always changed the first light Home Assistant listed, and there was no way to choose another one. Without a device in the new field it is still the first light, now the first by its name. A fader or a knob that cannot reach its device says so.
- A key that is on kept its text on the deck but lost its name in the inspector when it had no text of its own for that state.
- An OBS scene key made by a template, the API or an assistant lost its scene when the page was shown, so a press did nothing.
- A paused OBS recording no longer looks like a stopped one.
- After a change of page the keys for OBS scenes, the replay buffer, Discord mute and playing sounds show the right state at once, and a key no longer takes over the lit look of the one that was in its place.
- The YouTube viewers key updates itself every minute while it is on the deck. Before, it showed a number only after a press, and one key overwrote the number of all the others.
- Without an API key the YouTube viewers key showed all views the stream ever had instead of the number watching now, and in the EU it always said "offline" (YouTube answered with its consent page).
- Spotify: **Like** and the liked mark use the new addresses of Spotify. Spotify removed the old ones for personal apps in 2026, and the key fails without them. It also asks what plays before it likes a song, so it cannot like the one before.
- Settings → Spotify: **My playlists** shows the playlists it loads.
- A profile file that another program held at the wrong moment (a virus scanner, a sync program) could be replaced by an empty profile, or stop the app with an error. It is left alone now.
- A profile or package made by a newer version of MasterHub is refused with a message instead of being imported without the parts this version does not know.
- The ring, the marks and the caption of a timer or a value on the dial were invisible when the dial's colour is black, as it is in a new profile. They now use the standard colour.
- A dial set to "Clock", by the import of an official profile or by the suggestion for a new module, never showed one.
- "When" rules of the knobs and the dial did nothing after the start of the app or a change of profile, until something else changed (for example the page).
- Polish words shown in every language: names of new pages, folders and profiles, the back key of a folder, the names of the palette colours, "Nothing playing", errors of a profile import, and parts of the plugin store. Names already saved stay as they are.
- About 330 texts per language were still in English in German, Spanish, French and Japanese: the Spotify, VLC, Voicemod and Home Assistant cards, the knobs and the dial, virtual desktops, the panoramic wallpaper, Discord messages and the startup settings. The JetKVM tip in these languages described something else than in English.
- Razer: a polling rate above 1000 Hz was followed by the old command for 1000 Hz. A mouse plugged in elsewhere, or changed from cable to wireless, was not found again until a restart. "DPI up" could lower the DPI when the current one was not one of the stages.
- Razer and Wooting keys that did nothing (no device, a setting it does not know, an empty Wooting profile) looked as if they had worked. They now show the failure and the reason. The window no longer stands still while the device answers.
- Wooting: an answer that came late could be written into memory the program had already given back. "Next profile" now counts from the profile chosen on the keyboard itself.
- The reason of a failed key was in English in every language when a service refused the command.
- Removing a page no longer renames a page whose own name starts like a numbered one (for example "Strona główna").
- A key set from outside with an action and no label was blank on the deck. It now shows the action's sign and short name, and the preview shows the same.
- A key that is switched on and has no label or picture for that state keeps its normal label instead of going blank.
- A key whose label was emptied could still be drawn with the sign of its action, when the same key had been drawn without a label before.
- Voicemod sound keys never played anything.
- Discord: a voice channel or push-to-talk that Discord refused was shown as done.
- Twitch: a refused login no longer counts as a connected chat.
- A clip, marker, raid or ad that Twitch refused, a clip on Kick and a YouTube status that could not be read were shown on the key as done. The key now shows the failure and the reason.
- Kick keys for chat modes and clearing the chat say that Kick has no API for it, instead of "the service refused".
- Spotify: what is playing is shown also on devices whose volume Spotify cannot set. Links with a page language (`open.spotify.com/intl-de/…`) work.
- Keys put back on the base get the brightness you set, not 100 %. A key held while the module is taken off no longer stays pressed, so push-to-talk ends.
- While Windows falls asleep or shuts down, the modules that were just handed back are no longer taken again, and closing the app waits for a module that is just being connected.
- Restoring the oldest backup while 30 were kept deleted that backup first and then all profiles. The backup you restore is never cleared away now, and nothing is changed when the copy of the current state cannot be saved.
- With "one brightness for all" on, picking a profile wrote the brightness of its last module over all its others. The profile keeps what was saved; moving a slider still sets them all.
- Going to the first page, to the page already shown, back to a page, removing a folder, or a key that goes to the profile already on the deck, within a moment after changing a key lost that change.
- A module that was taken off and put back stayed without its colours until they were changed.
- Live values: one address or command that did not answer held up all the others for up to 10 seconds. Each is fetched on its own now.
- Live values: a command that writes a lot of error messages never finished and showed "–".
- Live values: a calendar event that was moved far from its usual date was missed, and a moved or cancelled date written in another time zone than its series was not recognised.
- Local API and MCP: changing the same key on two pages in one request was refused as a duplicate, and an empty entry in the list gave an error 500 instead of a reason.

## [0.4.0] - 2026-12-23

### Added
- **Living deck**: a moving scene behind the keys (aurora, rain, snow, fireflies, embers, waves or stars), for the whole profile or one page. Colour, speed and density can be changed, a press sends a ripple over the deck, and the base, faders and knobs can take the scene's colour. Wallpaper tab → scene.
- Tray → **Pause deck**: gives the screens back to the hardware and leaves the deck alone until you switch it off again.
- A module that is plugged in but does not answer is named in the window, with what to do about it, instead of only "Disconnected".
- Settings → a switch that hands the deck back on exit with its screens on, instead of turning everything dark. Off by default.
- Knobs, rollers and the dial can turn the volume of one source in the mixer of OBS or Streamlabs Desktop, also through the local API and the MCP tools (`ObsSourceVolume`, `StreamlabsSourceVolume`).
- Sound keys and timer end sounds play `.ogg` files (Vorbis).
- Timer keys: a line around the key can show the time left. Off by default.

### Security
- The local plugin server answers only pages opened by MasterHub itself, and a plugin can open only web addresses.
- Keys pressed while Windows is locked are forgotten, and the deck stays dark until the PC is unlocked, also after sleep.
- Importing a `.json` or `.mhz` profile asks first when the profile can run, open or type something, as `.mhdeck` already did. The list now also covers knobs, the dial and live-value keys.
- An imported live-value key no longer brings the name of a saved token: choose the token again on the key.
- Shortcuts that close or delete something are recognised in every spelling when an assistant sets them.

### Changed
- Installed plugins of the Stream Deck app are only read; MasterHub no longer writes to that app's folder.
- A plugin key keeps its own settings, title and picture per page and profile.
- The label typed on a plugin key stays when the plugin sends a title of its own.

### Fixed
- Key edits are no longer lost after switching to another profile and back.
- A restored backup is no longer overwritten by what the deck still shows.
- Push-to-talk ends when the page or profile changes while the key is held.
- Hold to reset and double press work on timer keys.
- Rotating the deck no longer blanks the keys; on an upright deck the keys and the labels on a wallpaper are where they belong.
- Shortcuts for Spotify, VLC and Teams go only to that program, never to another window in front.
- Saving the Spotify card keeps the sign-in. Saving an integration keeps the intervals set in its file.
- "Play playlist" works without a Web API sign-in, and a key says so when nothing was played.
- Streaming, recording and voice keys show the state the program reports, not the state that was asked for.
- When a service answers only after the page changed, the key that is in that place now is no longer marked or switched on.
- Home Assistant connects later when it could not be reached at start, and stops asking with a token that was refused.
- Multi-action keys from the official app's `.mhz` files run their steps.
- "Close application" no longer freezes the app when a program asks about unsaved changes.
- "Check profile" no longer freezes the window when a file is on a network drive that does not answer.
- Updating a running plugin keeps the old version when it cannot be replaced; a plugin with several keys is started once and is told about each key once.
- Calendar keys show the right day for events such as "second Tuesday of the month".

## [0.3.0] - 2026-12-20

### Added
- Several keys at once in the Studio: Ctrl + click adds a key, Shift + click takes a rectangle, Ctrl+A all. Copy, cut, paste, paste look and clear then work on all of them as one undo step, and the inspector changes their colours, background, pattern and frame together. A copied group keeps its shape when pasted.
- Shortcut packs for GIMP 2.10, Kdenlive and Audacity.
- Image tab → **Pattern**: dots, stripes, a grid or checks, faint, over the key's colour.
- Right-click a key → **Save the key's picture** (PNG, 72×72 as on the deck) or **Save this page as an icon pack** (`.streamDeckIconPack`). Only pictures, labels and action names are written.
- A fader can move one source in the mixer of OBS or Streamlabs Desktop. The app connects when the fader is moved and says so when the program or the source is not there.
- Key styles (background, pattern, frame, badge, animation, mirrored picture) through the local API and the MCP tools `set_control` / `preview_key` (`style`), and in `masterhub-cli key` (`--style`, `--pattern`, `--frame`, `--badge`, `--badge-color`, `--motion`).
- Settings → Twitch → **Sign in with a code**: with the Client ID of your own Twitch app (type Public) there is no token to make by hand, and the sign-in renews itself.
- Image tab → **Use for new keys**: keys of the profile then start with this key's colours, background, frame and fonts. Existing keys stay as they are.
- A warning when the text of a key is hard to read on its background.
- A `.streamDeckPlugin` or `.streamDeckIconPack` file can be opened from Explorer. A plugin is asked about first; the installer takes these types only where no other program has them.
- Settings → **Streamlabs Desktop**: address, port and token, with Connect.
- Streamlabs keys show the truth: live, recording, replay buffer, studio mode and the scene on air.
- Streamlabs Desktop keys: stream, recording, replay buffer and saving it, studio mode and its transition, showing a source and muting one.
- The dial shows which mode a "Modes" control switched to.
- A finished timer makes the edge light pulse orange (with the status lights on).
- Settings → **Your apps**: who reports a status now, with a button that puts a status key on the deck.
- `masterhub-cli app-state`: a script or a build reports what it is doing.
- Multi-state keys: each state can have a picture of its own; `.mhdeck` packages carry it.
- An AI assistant can make its own key pictures and short animations (`add_image`, `add_animation` in the MCP server; `POST /api/images` in the local API).
- "App status" key: shows what your apps or Claude Code sessions report (waiting, working, done, error) with its colour, and pulses while something waits for you.
- Key animations: pulse, shine or glow. Up to four keys on a page move at once; not on a wallpaper deck or plugin keys.
- Icon packs: add a Stream Deck icon pack (`.streamDeckIconPack`) in the icon library and put its pictures on keys.
- Key styles on the Image tab: gradient, glass or outline background, a frame in any colour, a badge of up to three characters and a mirrored picture. "Paste look" copies them. They are not drawn on GIF/video keys or plugin keys.
- `.mhdeck` packages can be opened from Explorer: the running app imports them (and still asks before anything that starts a program). The installer offers the file association.
- Microsoft Store apps get their own icon on a key.
- Shortcut packs in the profile templates for Chrome and Edge, Visual Studio Code, File Explorer and Zoom. Each pack lists the vendor pages its shortcuts were checked against and the date.
- Keyboard shortcuts can use punctuation keys (`` ` `` `-` `=` `[` `]` `;` `'` `,` `.` `/` `\`).
- Multi-state button: one key with 2–8 states, each with its own label, colours and action. A press runs the shown state and moves to the next one.
- Ready-made profiles also set up the faders, rollers, knobs and the dial.
- The local API and the MCP tools `set_control` / `clear_control` also change faders, rollers, knobs and the dial.
- Messages on the dial, from your own scripts and assistants: a short notification (the base's edge breathes in its colour), a status that stays until cleared, and a question whose 1–5 answers appear on the bottom row of keys. While a question is open the keys answer it instead of doing their job, and a press of the dial dismisses it. New routes `POST /api/notify`, `POST /api/status`, `POST /api/ask` + `GET /api/ask/{id}`. On a deck without a dial they are shown on the keys: a notification across the whole deck, a status on the top row, a question above its answers; a press on such a key closes it. A short text (up to 12 letters) is spread over the keys in big letters; a longer one is cut at its spaces only.
- `masterhub-cli notify`, `status-set` and `ask` (which prints the chosen answer).
- MCP tools `read_controls` (fader positions and held keys), `notify`, `show_status` and `ask_physical`, and `masterhub-cli --mcp-deck`: a server with only the tools that talk to the deck.
- Settings → "Dial": moving a fader, or turning a knob that sets the volume or the deck brightness, can show the value as a ring on the dial. Off by default.
- Diagnostics page: a test that shows colours on each module's screens and lights, the last input from the deck, self-checks of the PC (USB, plugin host, Node.js, Edge/Chrome, RTSS, password protection, autostart), what happened to the hardware in the last hour, and a problem report without personal data that you can read and copy.
- `masterhub-cli doctor` also runs those checks of the PC.
- The log page gets a line a minute with how much was sent to the deck, when anything was.
- OBS actions: pause recording, screenshot of the scene on air, mute a source, show/hide a source, switch scene collection or profile, toggle a filter.
- Twitch actions: Shield Mode (token scope `moderator:manage:shield_mode`), set the stream title, set the category.
- Turn job "Countdown minutes" for knobs, rollers and the dial.
- A "During a call" profile on the Profiles page, used while a call app or a browser records the microphone. Off by default.
- MCP tools `create_profile`, `add_page`, `delete_page`, `list_apps`, and Settings → "Claude" to connect Claude Desktop or Claude Code.

### Changed

- Importing a `.mhdeck` package now shows it on the deck first: keys run nothing and nothing is saved until you choose Keep.

### Fixed
- A fader set to a Home Assistant light did nothing: there was nowhere to say which light. The inspector now has a field for it.
- Clearing a key through the API or an assistant left its frame, badge and animation on it.
- The speaker and microphone mute keys show what Windows says. Before, they only flipped their own look on each press, so after a restart or a mute made elsewhere they showed the opposite.
- A Cooler Master profile’s Streamlabs stream and record keys are imported as Streamlabs keys, not OBS ones.
- The Streamlabs scene key works: the app now connects to Streamlabs Desktop when a key needs it (before, nothing ever connected).
- A long word on a key is no longer cut in two: with automatic text size the letters get smaller first.
- Ready-made profiles label their keys in the language of the app, not only in English.
- The "Mode 2/3" notice named the mode with an internal identifier instead of its translated name.
- The "runs as administrator" warning now also appears for "Type text" and the seek keys.
- The picture on the dial is no longer sent again when it has not changed.
- The window no longer freezes while a plugin file is being unpacked, and closing the app never waits more than five seconds for plugins.
- Errors that were silently ignored now leave a line on the Logs page and in the diagnostics report (once per place for each run).
- Clearing a key through the API or an assistant left its picture on it.
- Messages of the integrations (Discord, JetKVM, OBS, Spotify, Twitch, VLC, Voicemod, YouTube, plugins) now follow the language of the app.
- Some symbols on keys (for example Discord push-to-talk) had an empty box next to them.
- Words drawn on keys and on live pictures (for example "Plik", "Wycisz", "Połączono") now follow the language of the app.
- Integration status messages are red, blue or green in every language, not only in Polish.
- Messages, dialog titles, default names and the names of symbols that were Polish in every language are now translated.
- Titles that mix a symbol with letters such as ł or ą (for example "✕ Błąd") showed empty boxes instead of those letters.
- Drawing an SVG picture (from a package, a plugin or a chosen file) could contact any server it named. External addresses and files an SVG points to are no longer loaded.
- An AI assistant (MCP) could hide an action it is not allowed to use inside a conditional action, for example shutting the PC down on a plain press. The actions inside are now checked too.
- Dragging the zoom or position of the whole-keypad wallpaper now moves the picture on screen at once; before, nothing changed until the slider was let go. The keypad gets the new picture when the slider rests.
- With a mapped network drive whose server was off, the app took some 20 seconds longer to start.
- The colour pickers showed an opacity slider that could not be moved; it is gone (colours on the deck have no transparency).
- Japanese (and other non-Latin) text on keys could be drawn as empty boxes, because it was handed to the emoji font.
- A secret that cannot be encrypted is no longer written as plain text.
- The JetKVM certificate is pinned on first use; a changed one is refused until you forget the old one.
- "Paste text" puts the previous clipboard contents back.
- A web address inside a conditional action is no longer split at its colon.
- Per-app volume actions no longer look up and hold every audio session's process on each step.
- Shorter input reports from the deck are no longer read with leftover bytes of the previous one.
- Rollers showed an internal name for some turn jobs.
- A fader set to "Program on top", "Everything else" or a Home Assistant light stopped working after its profile was loaded again.
- Ready-made profiles had no Spanish, French or Japanese names and descriptions.
- Some hidden failures (profile and settings loading, plugin folder scan) are now written to the log.

## [0.2.0] - 2026-12-19

### Added
- Live value keys: a calendar key blinks orange in the last 5 minutes before the next event, and a new "Press opens" field makes a press open a web address, file or program besides refreshing the value.
- The tray menu shows "Update to x.y.z…" when the update check found a newer version; it only opens the release page.
- "Link app…" also offers programs that were in front lately (kept in `apps.json`, only while a Smart Profile rule is active or the assistant is on; see PRIVACY.md).
- `POST /api/preview` and the MCP tool `preview_key` draw a key the way the deck would show it (a 72×72 PNG) without saving anything, with the same checks as a write.
- Crash guard: after a real crash (an unhandled exception or a Windows exception such as an access violation) MasterHub is started again in the tray, at most 3 times in 10 minutes; it is not restarted after Task Manager "End task", a normal quit or a Windows shutdown. The next start shows a banner and `last-crash.json` in the data folder holds a report with names, paths, addresses and secrets removed.
- A knob's click and the dial's click can now have a Hold and a Double binding next to the tap (Inspector, under the click action). Without one the click works as before; with one the tap waits for the release so the gestures can be told apart. A Hold that shuts the PC down is held as long as a power key.
- "When" rules for the knobs' LED rings and for the dial (Inspector, "Looks"): while a condition holds (CPU/RAM/GPU load or temperature, music, muted microphone or speakers, a program in front, time of day, an app waiting) the ring lights in the rule's colour, or the dial shows it when it shows a colour and not a picture. They share the timer and the signals of the key rules and cost nothing without a rule; nothing is lit until you add one.
- New key action "Lighting effect" (Action library → System): a key puts the base's edge light, the faders or the knobs in an effect (static, breathing, strobe, spring, cycling, random, wave, water, rainbow, off) with an optional colour and speed, or gives them back to the profile (`all:profile`). It also works inside a multi-action and as a toggle. The parameter is `target:effect[:#rrggbb][:speed]`, e.g. `base:breathing:#ff0000:60`. An effect is "for now": it ends when the key says `profile`, another profile is applied, or the deck wakes up.
- Status lights: "Red during a call" - the base's edge turns red while Zoom, Teams, Discord, Slack, Webex, Skype or a browser is recording the microphone (checked every few seconds, only while the status lights and this option are on; see PRIVACY.md).
- LED level: a fader's LED, or the ring of a knob that sets the main volume, can follow the value it sets ("LED follows the value" in the Inspector): dark at the bottom or when muted, up to the chosen brightness at the top. Off by default.
- Settings → "Crash recovery": a switch for starting MasterHub again after a crash (on by default).
- "What's new": after an update the changes since the version you last saw are shown once, from the changelog built into the program. A new install only remembers the version; while the app sits in the tray the window waits until you open it. Notes are in English.

### Changed
- A deck with no saved profile now starts dark: every LED is off, and the keys and the dial are backlit and black (the new empty profile no longer lights the knobs and the dial green, and an empty black key is plain black instead of a card with a faint outline). A profile you already saved keeps its own colours.
- Avalonia, the UI toolkit, is updated to 12.2.1.

### Fixed
- When MasterHub starts with Windows and goes straight to the tray, clicking the tray icon (or "Open MasterHub") now brings the window up. Before, the window was hidden again at once, so only the tray worked.

## [0.1.4] - 2026-11-15

### Fixed
- The automatic checks run one test project at a time and try a failed run again (reporting every failed test), so a slow build machine no longer blocks a release. (0.1.2 and 0.1.3 were never published: their checks failed.)
- Several timing-dependent tests (key hold, hold repeat, double tap, wallpaper timer) wait for the result instead of a fixed short time, so the automatic checks no longer fail on a slow build machine.

### Changed
- Releases come as a proper installer (`MasterHub-Setup-<version>.exe`, per-user, no administrator rights, uninstaller keeps your profiles) and as a portable zip with just two files (`MasterHub.Avalonia.exe`, `masterhub-cli.exe`) instead of a folder of about 260 files. Same application as 0.1.1 (0.1.2 was never published: its automatic checks failed).

## [0.1.1] - 2026-11-15

Same application as 0.1.0, released from the commit whose automatic checks all pass.

### Fixed
- A timing-dependent test (hold override of a key) no longer fails on a busy build machine; CI reports failed tests as annotations.

## [0.1.0] - 2026-11-15

First public release (pre-release: not every part has been tried with real hardware yet).

### Added
- Local HTTP API (loopback + bearer token) and the `masterhub-cli.exe` command line client (`status`, `profiles`, `profile`, `key`, `lights`, `doctor`).
- Opt-in assistant: profiles prepared for installed apps and games, hints about apps without a profile, new modules and unused keys. Everything stays on this PC.
- Profile drafts (try a change, keep or discard it), quarantine of broken profiles, profile import/export packages.
- Knobs and dial display modules, audio and media actions, timers, smart profile rules (see `docs/ROADMAP.md`).
- Claude Code status on the deck: `masterhub-cli --claude-hook`, `POST /api/agent`, `POST /api/state` / `GET /api/status` (six shared states), "When" rules and `{status}` tokens, orange edge pulse while something waits for you.
- Wallpaper of the whole deck: a GIF or a video works like a picture, it can be zoomed and moved as one piece, and keys with text no longer cut a hole in it (the text is laid over the wallpaper).
- Key properties are split into tabs: Action, Text, Image, Rules, Wallpaper; font and position are folded away under each text.
- Deck brightness keys: brighter, dimmer, cycle levels (never below 1%).
- Update check (off by default; needs a GitHub repository to be entered; only announces, installs nothing).
- MCP design server `masterhub-cli --mcp` with limits for assistants enforced in code (see `docs/MCP.md`).
- Press / Hold / Double: a Hold or Double action no longer draws a bare key on the LCD.
- Icon library: 2 359 Lucide icons (ISC), searchable, in any colour, become the key's picture ("Icons" in the Image tab).
- Power keys show a bar that fills while you hold them; "Clear all keys on this page" (asks first, one Ctrl+Z brings them back).
- Profile check: after an import and with "Check" on the Profiles page, a list of controls that point at something this PC lacks (program, file, picture, sound, audio device, OBS scene, Home Assistant entity, plugin, a name that opens nothing).
- "Make a language file" in Settings (all texts in English for translating) and safer loading of own language files.
- Banners in the window for failed key actions and warnings, e.g. when the program in front runs as administrator and Windows would drop the key presses.
- The autostart entry is renewed for the current program path at every start; the log shows outbound calls per host once a minute.
- Stream Deck plugins: a badge and plain reasons when a plugin cannot run here, a CPU flag for busy plugins, Node.js resolved by the version the plugin needs (download from nodejs.org only after you agree, checksum verified), actions with more than two states, and the uninstall question lists the keys that use the plugin (`docs/STREAMDECK_COMPAT.md`).
- Small actions: type text without the clipboard, seek with the player's own keys, volume and mute of the program in front (key, knob, fader), push-to-talk / push-to-mute, "Everything else" fader, "Call a URL", knob/dial modes, deck brightness on a knob, optional Windows volume popup for faders.

- The title bar says "Connecting…" (amber) for the first seconds while the deck is still being found, instead of a red "Disconnected"; a deck that goes away later is still reported at once.
- Spotify is asked far less often (about 240 requests an hour instead of 1 800): shortly after the track is due to end, every 15 s while playing, every 30 s when paused or idle, never sooner than Spotify's Retry-After. Pressing a key still refreshes at once; a pause made in another app can take up to 15 s to show.
- Tray menu: a list of profiles (the current one ticked), "Start with Windows" and "Open data folder".
- Key text in Japanese, Chinese, Korean and other scripts the chosen font lacks is drawn with a system font that has them instead of empty boxes.
- Importing an official `.mhz` profile: an action without an equivalent stays as a key labelled "Not supported: name" (lost multi-action steps are named too, unmapped sliders, rollers, knobs and the dial go to the log) instead of vanishing.

### Changed
- The Stream Deck plugin store reads its index from the public OpenAction plugin registry (`openactionapi.github.io`), which also gives each plugin an icon; plugins are still downloaded straight from their GitHub repositories. An earlier index file in the cache keeps working when the registry cannot be reached.

### Fixed
- The WebSocket server of the plugin host no longer trusts the Origin `null` (a sandboxed frame of a foreign web page); the local API no longer returns exception texts in its 500 answers (they go to the log).
- Profile rules: a rule rebuild (e.g. after saving a profile) no longer makes the deck stay on a game profile after leaving the game; a window change that arrives while another is being evaluated is no longer lost; the foreground hook no longer waits a second for itself when stopped from its own callback.
- A damaged section of `settings.json` no longer sends the whole file to quarantine (only an unreadable file does); closing a plugin socket now sends its close frame; the deck manager no longer disposes a token its still-running poll thread uses.
- Stream Deck plugins made only for Linux or macOS (e.g. a `run.sh` launcher, `OS: linux`) never ran on Windows and the store still said "installed and started". They are now recognised ("Made only for Linux, not for Windows"), a plugin installed from the store that cannot run is taken out again with the reason, and the message after an install says honestly whether the plugin runs, cannot run, or started but did not answer.
- Key properties tabs: the blue marker of the selected tab no longer touches the label.
- Choosing an action is done in one place, the Action library (search + categories): the Action tab of a key shows what Press / Hold / Double does now with "Change…" (opens the library for that slot, with a banner and a way back to Press) and a clear button; the long flat lists of actions are gone from the properties, which keep only the settings of the action.
- Tray menu looks like the rest of the app (dark card, rounded corners, real check marks / radio dots for the current profile and the switches); right-click menus use the same style.
- A picture, GIF or video on a single LCD key now fills the whole key: no black margin, no rounded corners cut out and no frame on top (also for Stream Deck plugin pictures). A key that is toggled on and has no second picture of its own still shows a thin ring.
- A photo chosen after a library icon (or after zooming another picture) starts at "Fill" with no zoom or offset instead of keeping "Fit" with black bars.
- A key picture replaced under the same file name is drawn again instead of the old cached image; an unreadable key picture is noted on the log page.
- Multi-action keys now run their steps (they did nothing before); pauses are capped at 10 s and do not block the app.
- Starting or stopping a Stream Deck plugin asked "Uninstall plugin?".
- The red "failed" corner and the new hold bar no longer throw on a broken key picture.
- The language loader no longer tries to read the profile templates as translations (an error per template at every start); the preset icons of a key no longer log binding errors.
- Settings: saving a setting on the Settings page no longer resets the assistant's opt-in and answers.
- `ObjectDisposedException` when browsing or installing Elgato Stream Deck plugins (icons were disposed while still on screen).
- Floating hints and dialogs are now opaque and readable over any page.

## 2026-10-23
### Fixed
- Stream Deck plugins: `HttpRequestException` flood, lazy icon loading, full plugin settings and protocol options.
- Binding error on the Action Store page; idle plugin start-up exit.
- Graceful shutdown: no `ObjectDisposedException`, `HttpListenerException` or `WebSocketException`.
- Start-up `WebSocketException`, orphan node processes, redundant licence file.

## 2026-10-22
### Added
- Stream Deck plugin settings window; Stream Deck runtime, Home Assistant, three Knobs and Dial Display modules, unified documentation.

## 2026-10-18
### Added
- Initial project files and MIT licence.
