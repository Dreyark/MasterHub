# Changelog

All notable changes to MasterHub. Format: [Keep a Changelog](https://keepachangelog.com/en/1.1.0/).

## [Unreleased]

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
