# Pace

A one-word reader for Linux, Windows, Android and the browser (WebAssembly), built with .NET 11, C# 15 and Avalonia 12.2.2. The desktop, mobile and web hosts share the same reader and playback logic.

## Start reading

With the [.NET 11 SDK](https://dotnet.microsoft.com/download/dotnet/11.0) and GNU Make:

```sh
make run
```

On NixOS, `nix-shell --run 'make run'` provides the SDK and the Linux graphics libraries. On other Linux distributions use an X11 or XWayland session with fontconfig and the [Avalonia Linux dependencies](https://docs.avaloniaui.net/docs/platform-specific-guides/linux). The desktop app and tests don't need the Android or WebAssembly workloads.

Choose **Try a sample**, open a text file, drop a file on the window, or use **Paste text**. The paste editor is editable even when the browser denies clipboard access. Input is plain text (UTF-8 or BOM-marked Unicode), up to four million characters. Source files, fenced code blocks and recognizable pasted code lines are detected automatically.

| Control | Behavior |
| --- | --- |
| Play or **Space** | Hold to read. Release to pause on the current word. Turn off **Hold to read** to toggle instead. At the end, play again to restart. |
| Previous or **←** | Restart this sentence or source line. From its first word, go back one sentence or line. |
| Next or **→** | Pause at the start of the next sentence or source line. |
| Speed slider or **− / +** | Set the base speed to 80–400 WPM. On mobile in landscape the controls sit on the chosen side. Desktop playback controls stay at the bottom. |
| Tap or hover | Look up the main word or a word in the paused excerpt. Tapping the playing word pauses first. The card shows progress while the definition loads. Close it or resume reading to cancel. |
| **Ctrl+O**, **Ctrl+V**, **Ctrl+Enter**, **Esc** | Open, paste, accept pasted text, dismiss a dialog or close the document. Some browser shortcuts are reserved by the browser. |

The reader starts at **200 WPM**, a 300 ms base interval. Familiar short words get a small reduction, long words get up to 15% extra, and a sentence ending adds 90 ms at the default speed. Negators aren't on the short-word list. Turn off **Adaptive timing** for a uniform interval. [science.md](science.md) explains how the studies informed those numbers and where they are still heuristics.

The paused excerpt keeps the current token in context. Code uses a small language-independent lexer: for example, `parseHTTPResponse_v2` becomes `parse`, `HTTP`, `Response`, `_v2`, whereas `!=` and `0.125` stay intact. It preserves the source spelling in the paused line and colors keywords, strings, comments and numbers. It isn't a compiler. Very long unbroken runs are shown in grapheme-safe pieces. Prose splitting works best in languages with word spaces.

## Settings and privacy

Use the top-right gear. **Appearance → Word size** ranges from 80–300% on desktop and 80–150% on mobile. Words shrink as needed to fit around the fixed focus point. The paused sentence has a separate 80–150% slider. Preview Inter, Lexend or OpenDyslexic, wider spacing, the focus letter and the dark theme. **Reading** controls playback, timing, dictionary access and motion cues. The left/right landscape setting appears only on mobile. Settings are stored as JSON:

- **Linux:** `$XDG_CONFIG_HOME/pace/settings.json`, normally `~/.config/pace/settings.json`. The first run creates it. Edit between launches. Comments and trailing commas are accepted; invalid JSON falls back to defaults. Writes replace the file atomically.
- **Windows:** `%APPDATA%\pace\settings.json` by default.
- **Android:** private shared preferences, `pace` → `settings`.
- **Browser:** this site's `localStorage` key `pace.settings`.

```json
{
  "wordsPerMinute": 200,
  "landscapeControls": "Right",
  "holdToRead": true,
  "adaptiveTiming": true,
  "highlightFocus": true,
  "definitions": true,
  "motionCues": false,
  "font": "Inter",
  "wordScale": 100,
  "sentenceScale": 100,
  "wideSpacing": false,
  "darkTheme": false
}
```

Reading works locally. Pace doesn't save the document. When definitions are enabled, a tap or a 400 ms hover sends the selected word and inferred language to [FreeDictionaryAPI.com](https://freedictionaryapi.com/). English glosses come from [Wiktionary](https://en.wiktionary.org/) under [CC BY-SA 4.0](https://creativecommons.org/licenses/by-sa/4.0/). The whole sentence is analyzed on-device. Language guesses can be unreliable for short fragments, code and mixed languages. Offline, missing and canceled results show nothing. Disable definitions when reading material whose individual words should stay local.

**Motion cues** are off by default. Eight small dots near the outer edges respond to rotation and, when available, linear acceleration. The word and guides stay still. Pace samples only during playback and doesn't store or send sensor data.

- Linux uses the [Industrial I/O interface](https://www.kernel.org/doc/Documentation/ABI/testing/sysfs-bus-iio): a readable `in_anglvel_{x,y,z}_raw` triplet in `/sys/bus/iio/devices/iio:device*` and shared or per-axis scale and optional offset values.
- Windows uses the default [Windows.Devices.Sensors.Gyrometer](https://learn.microsoft.com/uwp/api/windows.devices.sensors.gyrometer). A compatible device and driver must expose a gyroscope to the OS. The desktop setting is disabled if none is accessible.
- Android uses the system sensor manager. Secure browser contexts use `devicemotion`, subject to hardware, browser and permission support.

## Build and test

Run `make help` for the complete list. `CONFIG` defaults to `Debug`. Pass extra SDK options with `FLAGS`, e.g. `make apk FLAGS='-r android-arm64'`.

| Command | Requirements and output |
| --- | --- |
| `make build` / `make run` | Build / launch the desktop app on Linux or Windows. On Windows without Make, run `dotnet run --project src/Pace.Desktop` in the repository root. |
| `make publish-linux` / `make publish-windows` | Publish a framework-dependent .NET 11 build to `artifacts/linux-x64/` or `artifacts/win-x64/`. Override `RID=linux-arm64` or `RID=win-arm64` for ARM64. The Windows target requires Windows 10 version 2004 or newer. |
| `make web` | `dotnet workload install wasm-tools`, Python 3. Open **http://localhost:5235/**. |
| `make publish-web` | Serve `artifacts/web/wwwroot/` over HTTP(S), including `.wasm` as `application/wasm` and `.dat` as `application/octet-stream`. Serve the `.br`/`.gz` variants with matching `Content-Encoding` when available. |
| `make android` | `dotnet workload install android`, JDK 21, Android SDK `platforms;android-37.0`, `build-tools;37.0.0`, `platform-tools`, `JAVA_HOME` and `ANDROID_HOME`. Runs on an attached device or emulator. Minimum API 24. |
| `make apk CONFIG=Release` | Builds `src/Pace.Android/bin/Release/net11.0-android/app.pace.reader-Signed.apk` for local installation. Use your own signing configuration for distribution. |
| `make workloads` / `make check` | Install both optional .NET workloads / build the entire solution and run its tests. |
| `make test` | All xUnit tests. `make unit`, `make integration` and `make e2e` select individual suites. E2E drives the real Avalonia controls with Skia in a headless window. No emulator, display server, API key or live dictionary required. |
| `make browser-install` / `make browser-e2e` | Optional Playwright Chromium installation / test the published WebAssembly build on a temporary loopback server. An existing Chromium can be selected with `CHROMIUM_PATH`. On NixOS set `PLAYWRIGHT_NODEJS_PATH` to a native Node executable as well. |
| `make bench` | Run the [BenchmarkDotNet suite](benchmarks/Pace.Benchmarks/Program.cs) in Release. Use `FILTER='*Parse*'` or `BENCH_ARGS=''` for a longer run. See [performance notes](benchmarks/README.md). |

`src/Pace.Core` handles segmentation, navigation, timing, language inference, sensor filtering and settings. `src/Pace` holds the shared UI and render-aware clock. The three sibling hosts supply platform lifetimes, settings and sensor adapters. The SDK selects its stable C# version from `net11.0`; `global.json` permits newer stable .NET 11 SDK feature bands.

## Data and assets

The small local model uses ranked two- and three-letter sequences for English, German, French, Spanish, Italian, Dutch, Norwegian, Portuguese, Danish and Swedish, plus script heuristics for Russian, Korean, Japanese and Chinese. `make profiles` regenerates the checked-in data from [NTextCat Core14 0.3.65](https://www.nuget.org/packages/NTextCat/0.3.65) ([MIT](src/Pace/Assets/Licenses/NTextCat-MIT.txt)). This is a separate maintenance step; normal builds use the embedded model.

[Inter](https://rsms.me/inter/), [Newsreader](https://github.com/productiontype/Newsreader), [Lexend](https://github.com/googlefonts/lexend) and [OpenDyslexic](https://github.com/antijingoist/opendyslexic) are distributed under the [SIL Open Font License](src/Pace/Assets/Fonts/). The title uses a static Newsreader instance (optical size 42, weight 550).
