namespace MasterHub.Cli.Mcp;

/// <summary>The text of <c>masterhub://design-guide</c>: what an assistant needs to know before it designs keys. Written from this project's own hardware notes.</summary>
internal static class DesignGuide
{
    public const string Text = """
        # Designing a MasterHub deck

        ## The hardware
        - **Keys**: 15 LCD keys in a grid of 3 rows × 5 columns. `keys.0` is top left, `keys.14` bottom right. Each key is a 72×72 pixel picture, so a label must be short: **12 characters or fewer**, one or two words. A longer label may be cut off.
        - **Faders, knobs, dial, rollers** exist on other modules; see below how to set them.
        - **The roller module has no lights.** Never plan colour for it.
        - Lights: the base's edge light and the faders/knobs can be set with `set_lights` (profile, off, color, rainbow). It is not saved in a profile and stays until another profile is applied.
        - A key can also set the lights: the action `LightingEffect` with the parameter `target:effect[:#rrggbb][:speed]` (target `all`, `knobs`, `faders` or `base`; effect `static`, `breathing`, `strobe`, `rainbow` … or `off`; `all:profile` gives the lights back). Use it for meaning, not decoration: base breathing orange for "needs attention", red for "live".

        ## Making a key
        - One key = an action (`list_actions`) + how it looks (`title`, `subtitle`, `background`, `text_color` as `#rrggbb`).
        - With an action alone a key shows the action's sign and short name; a `title`, an `icon` or an `image` of its own says more.
        - A change without `action` only changes the look and keeps what the key does.
        - `keys.N:hold` and `keys.N:double` are extra bindings of the same key (press and hold, double press). They take an action and parameter only; the look belongs to the key.
        - A key that shows what an app or a Claude Code session reports (waiting, working, done, error) with its colour: the action `AppStatus`, on `keys.N` only. `parameter`: empty = everything (the most urgent one), `claude`, or `source/id`. It pulses by itself while something waits.
        - A key with 2–8 states that cycle on each press: the action `MultiState`, on `keys.N` only. `parameter` is JSON: `{"states":[{"title":"Mic on","action":"MicMute"},{"title":"Muted","action":"MicMute","backgroundColorHex":"#B3261E"}]}`. A state takes `title`, `subtitle`, `backgroundColorHex`, `textColorHex`, `action`, `parameter`; a press runs the shown state and shows the next. The key does not follow what happens outside the deck.
        - A key that changes with what happens: `rules`, e.g. `[{"when":"mic_muted","background":"#B3261E","title":"Muted"}]`. Also for a knob or the dial (colour only).
        - A timer key: the action `TimerCountdown`, `TimerPomodoro` or `TimerStopwatch` with `timer`, e.g. `{"seconds":600,"ring":true}`. Its end sound is picked in the Studio.
        - **Icons:** give `icon` to `preview_key` and `set_control`: `lucide:<name>` (find names with `list_icons`, 2,300+ line icons) or `emoji:<one emoji>`. It takes the colour of the key's text unless `icon_color` says otherwise. It fills the middle of the key, so set `title` and `subtitle` to "" or look at the preview first. Prefer a library icon to drawing your own.
        - **Own pictures:** `add_image` takes SVG (or a PNG/JPEG in base64) and returns an id; give it as `image` to `preview_key` and `set_control`. Draw on a square, keep shapes big and few (the key has 72×72 pixels) and leave room for the label, or set `title` and `subtitle` to "" to show the picture alone. `add_animation` takes 2–60 frames; use it sparingly, a moving key draws the eye and only fits something that is happening. Do not copy logos or characters that are not yours to use.
        - **Extras** (`style`, keys only): `background` flat / gradient / glass / outline, a faint `pattern` (dots, stripes, grid, checks), a `frame` colour, a `badge` of 1–3 characters with `badge_color`, a slow `motion` (pulse, shine, glow), an `effect` on the whole key (film, glitch, neon). One or two of them on a few keys help to tell groups apart; all of them everywhere is noise. Keep `motion` for something that matters now.
        - **Look before you save:** `preview_key` takes the same fields as `set_control` and returns the 72×72 picture the deck would show, without changing anything. Check that the label fits and the contrast is readable.
        - Keep contrast: a light background needs dark text. Prefer a few calm colours and one accent over every key in a different colour.
        - **Orange means "needs your attention", red means "live or muted", green means "ready".** Do not use them for decoration.

        ## The living deck
        - `set_scene` puts a slowly moving scene behind the keys (aurora, rain, snow, fireflies, embers, waves, stars) of one `page` or of the whole profile; `clear` takes it off and the page's wallpaper comes back.
        - It is saved in the profile. `set_lights` is not: use `lights_follow` when the lights should go with the scene.
        - It is decoration and the labels lie on top of it: set it only when the user asks for it, and keep speed and density near 100.

        ## Faders, rollers, knobs and the dial
        `set_control` and `clear_control` change these too. They belong to the whole profile (no `page`, no title).
        - `faders.0` … `faders.4`: `action` is a target (`MasterPlayback`, `MasterRecording`, `ForegroundApp`, `EverythingElse`, `Process` with the process name as `parameter`, `HomeAssistantLight` with the entity id of a light, media_player, cover, fan, climate, number or input_number, `ObsSource` and `StreamlabsSource` with the name of an audio source in its mixer, `DiscordMicVolume` and `DiscordVolume` (what the user hears), `SpotifyVolume` (the device Spotify plays on)).
        - `rollers.0`, `rollers.1`, `knobs.0` … `knobs.2`, `dial`: `action` is a turn job (`MasterVolume`, `ScrollVertical`, `ScrollHorizontal`, `MediaTrack`, `DeckBrightness`, `ForegroundAppVolume`, `MediaSeek`, `TimerMinutes`, …; `Modes` takes 2–4 of them as `parameter`; `ObsSourceVolume` and `StreamlabsSourceVolume` take the name of an audio source; `HomeAssistantLightBrightness` takes an entity id like the fader, or nothing for the first light; `DiscordMicVolume`, `DiscordVolume`, `SpotifyVolume`).
        - `knobs.N:press`, `:hold`, `:double` and `dial:press`, `:hold`, `:double` are the click: `action` is an action as for a key.
        - `color` and `brightness` (0–100) light a fader or a knob and colour the dial. The rollers have no lights.
        - `dial` also takes `face` (`image`, `clock`, `live_value`), `live_value` (weather of a city, a Home Assistant entity, the battery of the mouse, the viewers of a Twitch, Kick or YouTube channel, with `before`, `after`, `maximum` for the ring, `warn_at`, `alert_at`), `show_timers`, and `more_faces`: up to 5 more screens that the turn job `DialFaces` goes through.
        - `live_value` also goes on a key: `keys.N` without `action`, with a `title` that says what the value is.

        ## Profiles and pages
        - `create_profile` makes an empty profile; `add_page` adds 15 more keys to one (`set_control` with `page`).
        - `delete_page` only removes a page with nothing on it.
        - `list_apps` says what is installed; use its `target` as the parameter of `OpenApplication`.

        ## What you may not do
        These rules are enforced by the app, not by this text. A refused change tells you why:
        - No action that calls an arbitrary service (`HomeAssistantCallService`): use `HomeAssistantToggle`, `HomeAssistantTurnOn` or `HomeAssistantTurnOff` with an entity id.
        - No scripts, installers or shells (`.bat`, `.ps1`, `.vbs`, `cmd`, `powershell` …) as the target of `OpenApplication` or `OpenFile`.
        - Anything that closes, quits, deletes or shuts down (`SystemShutdown`, `SystemRestart`, `SystemSleep`, `JetKvmPowerLong`, `JetKvmReset`, `CloseApplication`, shortcuts such as Alt+F4 or Ctrl+W) is accepted **only on a hold**: use the control id `keys.N:hold` (or `knobs.N:hold`, `dial:hold`).

        ## Working method
        1. `list_profiles`, then `get_profile` to see what is there. Do not replace what the user built.
        2. Change one profile at a time. Every write is all-or-nothing and the app takes a backup first.
        3. Use `activate_profile` only when the user asks to see the result on the deck.
        """;
}
