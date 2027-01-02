# Privacy

MasterHub has no account, no analytics and no crash reporting. Your profiles, usage data and settings live in `%APPDATA%\MasterHub` on your PC and are not uploaded anywhere. The test copy (`--test-copy`) keeps its own in `%APPDATA%\MasterHub Test`.

## Outbound connections

The app only contacts a service when you use the feature that needs it.

| Host | Why | When |
| :-- | :-- | :-- |
| `openactionapi.github.io` | Stream Deck plugin index and plugin icons (the public OpenAction plugin registry; nothing about you is sent) | You open the plugin store |
| `api.github.com`, `github.com`, `*.githubusercontent.com` | Plugin release downloads from the repository the index points to | You install a plugin |
| `api.open-meteo.com`, `geocoding-api.open-meteo.com` | Weather live value (the city name you typed is sent) | A key or the dial shows the weather |
| `api.spotify.com`, `accounts.spotify.com` | Spotify control | You connected Spotify |
| `discord.com` | Discord control | You connected Discord |
| `api.twitch.tv`, `id.twitch.tv`, `clips.twitch.tv` | Twitch control, signing in and renewing the sign-in | You connected Twitch or pressed Sign in; also for the viewers live value |
| `api.kick.com`, `id.kick.com`, `kick.com` | Kick control, signing in and renewing the sign-in | You connected Kick or pressed Sign in; also for the viewers live value |
| `www.googleapis.com`, `www.youtube.com` | YouTube control | You connected YouTube, or a key or the dial shows the viewers of a YouTube channel (the channel name you typed is sent, once a minute while it is shown; also your API key, if you entered one) |
| `homeassistant.local` (or the address you set) | Home Assistant | You set it up |
| OBS, VLC, JetKVM, Voicemod, Streamlabs, Teams | Your own PC or LAN, at the address you set | You connected them |
| `api.github.com` | Update check: the latest release of the repository you entered (nothing about you is sent) | You turned on "Check automatically" or pressed "Check now" |
| `www.google.com` | Opens the default browser | You use the "open browser" action |
| `nodejs.org` | Node.js for a Stream Deck plugin that needs it (index, checksum file and the zip) | You press "Download Node.js…" on a plugin card and agree |
| The address you entered | "Call a URL" key: the method, address and body you typed | You press that key |

Audio analysis, the assistant (app usage, key press counts), the colour of the album cover (read from the media controls of Windows, only while a living deck uses it) and the local API run only on your PC.
The log page shows once a minute how many outbound HTTP calls went to which host (host names only, no paths or tokens); the count stays on your PC.

The problem report on the Diagnostics page is made only when you press the button, stays on your PC and is sent nowhere; you copy it yourself. It holds the app and Windows version, the connected modules (serial numbers cut to 4 characters), the results of the self-checks, a few settings switches, the names of installed plugins, the hardware events of the last hour and the end of the log. Names, passwords, tokens, user folders and hosts that are not well-known public services are removed. Profiles, keys and song titles are not part of it.
"Make a language file" and the profile check work only with files on this PC. The local API listens on `127.0.0.1` and needs the token stored in `%APPDATA%\MasterHub`.

## Claude Code status

If you add the `masterhub-cli --claude-hook` hooks (see `docs/CLAUDE_CODE_HOOKS.md`), Claude Code tells the app on this PC only the session id, the project folder name, the event and the tool name of a permission. Prompts, tool inputs, messages and paths are never read from the hook input. Nothing leaves your PC, and the state is kept in memory only.

## Microphone use, installed programs, JetKVM certificate

- Only when you choose a "During a call" profile: every few seconds MasterHub looks at which programs are recording your microphone (the same check as "Red during a call"). No audio is captured, nothing is stored or sent.
- An assistant connected over MCP can ask for the list of installed programs and games (`list_apps`).
- `jetkvm-certificates.json` in `%APPDATA%\MasterHub` keeps the fingerprint of your JetKVM's certificate.

## Stored secrets

Tokens and passwords are encrypted with Windows DPAPI for your user account.

## Your data

The assistant stores `usage.json` (time in apps) and `presses.json` (key press counts) only while you have switched it on. Turning it off and choosing "Delete data" in Settings removes them.

While a Smart Profile rule is active (or the assistant is on), MasterHub remembers the programs that came to the front lately in `apps.json` (program name, where it was seen running, and the last window title, at most 40 programs) so you can pick them in "Link app…". The file stays on your computer, nothing is sent anywhere, and deleting `apps.json` in the data folder clears it.

While the status lights are on and "Red during a call" is checked, MasterHub looks every few seconds at which programs are recording your microphone, only to tell whether one of them is a call app or a browser. Only the program names are read, they stay in memory, and nothing is stored or sent.
