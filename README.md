# Atlas Tracker for Windows

Source available · Inspect the code for build 1798719392. See [release provenance](PROVENANCE.md) and [dependency notices](THIRD-PARTY.md).

## License scope

Atlas-owned client source is provided under [PolyForm Strict 1.0.0](LICENSE). Read the [official terms](https://polyformproject.org/licenses/strict/1.0.0) before use. They restrict commercial use, changes and redistribution. This source license does not govern use of the separately distributed official Windows binary or gameplay. Their respective terms continue to apply.

Third-party material retains its own terms. Any earlier MIT grants, including for previously provided Relay code, remain intact for the material covered. See [the earlier notice](MIT-NOTICE.txt). This does not extend MIT to later changes. GitHub public viewing and forking rights under its terms and rights under applicable law remain unaffected.

## Build and test

Windows x64, .NET Framework 4.x compiler, PowerShell 7, installed Edge WebView2 Runtime. Prepare a separate runtime directory with Node.js 24.24.0 win-x64 node.exe, the official SHASUMS256.txt renamed sums.txt and Node license renamed Node-LICENSE.txt. Extract Microsoft.Web.WebView2 NuGet 1.0.4443.33 under runtime/sdk, including lib/net462, runtimes/win-x64/native, LICENSE.txt and NOTICE.txt. Verify dependencies against their publishers before use. From the extracted source directory run

    ./build.ps1 -Runtime C:/path/to/runtime -Test

Output is local-data/Entropia Atlas Tracker.exe. Tests use synthetic log receipts, rotation, local history, pause, restart, delayed slot switching, mixed damage ticks and manual reconciliation. Gear search and catalog-dependent UI scenarios require separately cleared data. The default catalog contains three fictional weapons for inspection only. To supply an authorized Atlas-format JSON file add -Catalog C:/path/to/gear.json to the build command. Only use trusted files cleared for your intended use. The file is embedded in the EXE. See sample.json and EXCLUSIONS.md. No gameplay or login is required for tests.

## Data flow

AtlasLauncher.cs unpacks the private player runtime under %LOCALAPPDATA%/EntropiaAtlas/Player and runs Node and WebView2. tools/launch.mjs reads profiles.json. lib/collector.mjs tails the chosen file. lib/domain.mjs and lib/hunt.mjs parse events and serve a random loopback URL. tools/hunt.html and rotation.js calculate costs and display the overlay through AtlasFloat.cs. The local EntropiaAtlas folder stores hunts.sqlite, loadouts, path, preferences, window layouts and browser state. These files can include names and detailed receipts. Screen capture requires picking a display and destination and may include other windows. CSV and JSON exports stay local until shared.

Tracker clears legacy Tracker tray startup entries. Configured shortcuts may register Windows hotkeys. Optional cast observation checks only configured function keys while the game is foreground. A key observation needs confirmation. No game inputs are sent. Sharing is off on launch. Enable it explicitly to report public events, trades, kills and region. Stop reporting or quit to end sharing. Standalone Relay may still be running. The linked credential can be passed in memory to the child process. The developer command-line reporter also accepts environment configuration. See tools/volunteer.mjs.

## Permissions and connections

Use an ordinary Windows account. The selected Entropia Universe chat.log is read locally. The parser sees complete lines, including private channels. Review the channel checks in the parser before enabling sharing. Public trade messages can include seller names and any text posted in those channels. Avoid sharing from a log you do not control.

Network origin https://entropiaatlas.com
- Account linking posts a random pairing token to /api/relay-link/start and /api/relay-link/check and opens /connect-relay?device=… in the browser. The reusable connection in %LOCALAPPDATA%/AtlasRelay/connection is protected with Windows DPAPI for the current user. Other programs under the same Windows account can potentially use it.
- Public reporting posts JSON to /api/witness using a bearer credential. Events can include time, activity, actor, target, value, team and record flags. Optional trades include public seller and message. Kills include public combat announcements. See the included serializers for exact fields. The reporting path filters locally. It does not upload the log file.
- AtlasUpdates.cs checks /api/desktop/tracker on launch, periodically and by request. A connected client can fetch /api/desktop/tracker/file with the stored credential and stage a newer release even when reporting is off. It checks the signed manifest and SHA-256 before replacement. Later defers installation until exit. A restart can replace a self-build with the official binary. The local update state shares %LOCALAPPDATA%/AtlasRelay. Site links open in your browser. Network requests expose ordinary connection metadata such as your IP.
- Run only the tests in a clean VM if you want to avoid using existing account or profile state. Running the app normally shares local state with the installed client. No private signing tools, keys, user logs or service source are required.

The selected chat.log can contain private text. The local parser sees full lines. The slot selector saves private-slots-v1.json locally and can register Ctrl+Alt+number shortcuts while hunting. Disable optional shortcuts to avoid conflicts. The desktop reporter and the command-line environment configuration differ. Review tools/volunteer.mjs before running that script separately.

Saving a hunt remembers per-item markup in the local hunt journal. Later hunts reuse those rates until you change or reset them.

Use Enhancer stacks on a saved single-weapon loadout to set quantities. Check mismatches against the equipped item. Empty damage tiers affect future shots. Shrapnel uses exact quantity when compatible with the printed value.
