# Pace guide

Pace shows one word at a time by default on Linux, Windows, Android and the browser (WebAssembly). Built with .NET 11, C# 15 and Avalonia 12.2.2, the desktop, mobile and web hosts share the same reader and playback logic.

## Start reading

This experimental branch starts with **Seamless reading** and **Analog speed** enabled. Run this branch locally with `make run` or `make web`, or install the side-by-side Android build from `make preview-apk`. The [public browser app](https://roetlich.github.io/reader/) follows `main`.

With the [.NET 11 SDK](https://dotnet.microsoft.com/download/dotnet/11.0) and GNU Make:

```sh
make run
```

On NixOS, `nix-shell --run 'make run'` provides the SDK and the Linux graphics libraries. On other Linux distributions use an X11 or XWayland session with fontconfig and the [Avalonia Linux dependencies](https://docs.avaloniaui.net/docs/platform-specific-guides/linux). The desktop app and tests don't need the Android or WebAssembly workloads.

Choose **Try a sample**, **Open link**, **Open file** or **Paste text**. You can also drop a file on the window. Local files are plain text (UTF-8 or BOM-marked Unicode), up to four million characters. Source files, fenced code blocks and recognizable pasted code lines are detected automatically.

Long pastes open in editable parts so you can start reviewing the first lines right away. Use the arrows to move between parts, then **Read all parts** to read them as one document. Canceling an import keeps your place in the previous document.

### Try the reading gestures

Open **Try a sample**. Hold “water” in the second paragraph. The page switches to one word at a time, starting there. Release anywhere to see the page again with your current word highlighted. You can scroll vertically, hold another word, or resume from the highlight with **Play** or **Space**.

While holding a word or Play, slide **right** to go faster, **left** to go slower or **far left** to rewind one word at a time. The small bars beside the pace label show how far you've moved. Return to the starting point to resume at the base pace. Sliding never changes the stored slider setting. In toggle mode, drag Play to adjust the speed temporarily; playback continues on release. Holding a word always returns to the page on release.

Under **Settings → Reading**, turn off **Analog speed** for a numerical WPM readout and fixed slider control. Turn off **Seamless reading** to show the focal word and a sentence excerpt when paused. These preferences are independent.

| Control | Behavior |
| --- | --- |
| Play or **Space** | Hold to read. Release to pause on the current word. Turn off **Hold to read** to toggle instead. At the end, play again to restart. |
| Previous or **←** | Restart this sentence or source line. From its first word, go back one sentence or line. |
| Next or **→** | Pause at the start of the next sentence or source line. |
| Speed slider or **− / +** | Set 75–750 WPM in steps of 25. On mobile in landscape the controls sit on the chosen side. Desktop playback controls stay at the bottom. |
| Tap or hover | Look up a word on the page, in the paused excerpt or in focus. Tapping the playing word pauses first. With definitions off, a quick tap on the page moves the highlighted position. |
| **Ctrl+O**, **Ctrl+L**, **Ctrl+V** | Open a file, open a link, or preview the clipboard. Some browser shortcuts are reserved by the browser. |
| **Enter** in a link field, **Ctrl+Enter** in the text editor, **Esc** | Open the link, accept pasted text, or dismiss a dialog / close the document. |

The reader starts at **200 WPM average**, a target of 300 ms per word. **Adaptive timing** gives long words and sentence endings more time and some familiar short words less, balancing those changes across up to 32 words at a time. Turn it off for a uniform interval. At 750 WPM the target is 80 ms. Pauses and display delays can lower actual throughput; Pace waits for each word to render before timing it. [science.md](science.md) explains the evidence and tradeoffs.

**Settings → Reading → Short phrases** is off by default. Turn it on and hold “Willow” in the last paragraph of **Try a sample**. You should see “Willow Bridge” → “was” → “2 km”. Forward playback can group two or three words: short names, measurements, terms that recur together nearby and short Wikipedia link labels. The words keep their combined reading time. At 200 WPM with adaptive timing off, “New York City” stays up for 900 ms.

Pausing selects the first word of the phrase. Tap a particular word in the phrase to pause there and, if enabled, look up just that word. You can still hold any word on the page to start there, and rewind one word at a time. The [grouping rules](benchmarks/README.md#short-phrases-on-real-documents) are heuristic and can miss names or join unrelated words. Code stays token by token.

The paused excerpt keeps the current token in context. Code uses a small language-independent lexer: for example, `parseHTTPResponse_v2` becomes `parse`, `HTTP`, `Response`, `_v2`, whereas `!=` and `0.125` stay intact. It preserves the source spelling in the paused line and colors keywords, strings, comments and numbers. It isn't a compiler. Very long unbroken runs are shown in grapheme-safe pieces. Prose splitting works best in languages with word spaces.

## Read a link

Choose **Open link**, paste a public web address and select **Start reading**. If the clipboard contains a link, Pace can fill it in for you. **Ctrl+V** also recognizes a single HTTP(S) URL. **Paste text** always treats the clipboard as literal text. Both editors accept manual entry if clipboard access is unavailable.

- [Wikipedia](https://en.wikipedia.org/wiki/Plato) uses the full article in the linked language. [Stanford Encyclopedia of Philosophy](https://plato.stanford.edu/entries/plato/) entries include the introduction and main sections.
- A public GitHub [repository](https://github.com/AvaloniaUI/Avalonia) or folder opens its README. File links open Markdown as readable text or [source code](https://github.com/AvaloniaUI/Avalonia/blob/12.2.2/src/Avalonia.Controls/Slider.cs#L8-L11) with line navigation. `#L8` and `#L8-L11` select specific lines. Raw GitHub links work too.
- GitHub issues and pull requests include the title, description and conversation. Pull requests also include reviews and inline comments, merged in time order. Open the **Files changed** URL (`/pull/123/files`), `.diff` or `.patch` for the changes themselves. GitHub's public API rate limits apply.
- For other sites, Pace looks for article text, headings, paragraphs and code blocks. It skips common menus, ads, footnotes, bibliographies and block quotations. It strips surrounding quotation marks in prose and keeps quoted strings in code. Direct plain text and Markdown links also work.

Extraction is best effort. Pages that require sign-in or JavaScript, unsupported file types, and pages with no readable content can fail. If that happens, correct the address or choose **Paste text instead**. Each response is limited to 8 MiB and the resulting document to four million characters.

**Browser access:** Wikipedia and GitHub allow cross-origin requests. Stanford does not, so `make web` includes a same-origin endpoint for Stanford entry names only. On GitHub Pages, use **Paste text** for Stanford entries, or open the link in the native app. Other websites must allow your browser to fetch their content directly.

## Settings and privacy

Use the top-right gear. **Appearance → Word size** ranges from 80–300% on desktop and 80–150% on mobile. The guides expand with zoom to use the available space. The focus letter stays aligned horizontally, and the baseline stays fixed when you change zoom or a long word shrinks to fit. **Paused text size** adjusts the page and the sentence excerpt independently of the focus word, from 80–150%. Preview Inter, Lexend or OpenDyslexic, wider spacing, the focus letter and the dark theme. **Reading** controls playback, timing, dictionary access and motion cues. The left/right landscape setting appears only on mobile. Settings are stored as JSON:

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
  "darkTheme": false,
  "seamlessReading": true,
  "analogSpeed": true,
  "shortPhrases": false
}
```

Pace doesn't save the document or link history. Link import contacts the site or its public API only after confirmation. The browser's Stanford request sends the entry name to the Pace web host. Page scripts never run and embedded resources aren't downloaded. After import, reading works locally.

When definitions are enabled, a tap or a 400 ms hover sends the selected word and inferred language to [FreeDictionaryAPI.com](https://freedictionaryapi.com/). English glosses come from [Wiktionary](https://en.wiktionary.org/) under [CC BY-SA 4.0](https://creativecommons.org/licenses/by-sa/4.0/). The whole sentence is analyzed on-device. Language guesses can be unreliable for short fragments, code and mixed languages. Offline, missing and canceled results show nothing. Disable definitions when reading material whose individual words should stay local.

**Motion cues** are off by default. Turn them on to see small colored dots along the outer edges during playback. Each document gets a new pattern that stays the same through pauses. The dots respond to rotation or linear acceleration while the word and guides stay still. Short screens show fewer dots. Pace samples only during playback and doesn't store or send sensor data.

- Linux uses the [Industrial I/O interface](https://www.kernel.org/doc/Documentation/ABI/testing/sysfs-bus-iio): a readable `in_anglvel_{x,y,z}_raw` triplet in `/sys/bus/iio/devices/iio:device*` and shared or per-axis scale and optional offset values.
- Windows uses the default [Windows.Devices.Sensors.Gyrometer](https://learn.microsoft.com/uwp/api/windows.devices.sensors.gyrometer). A compatible device and driver must expose a gyroscope to the OS. The desktop setting is disabled if none is accessible.
- Android uses the system sensor manager. Secure browser contexts use `devicemotion`, subject to hardware, browser and permission support. Either platform can use linear acceleration alone if no gyroscope is available.

## Build and test

Run `make help` for the complete list. `CONFIG` defaults to `Debug`. Pass extra SDK options with `FLAGS`, e.g. `make apk FLAGS='-r android-arm64'`.

[CI](https://github.com/roetlich/reader/actions/workflows/ci.yml) runs the tests on Ubuntu and Windows and uploads the desktop builds and an Android test APK. The desktop builds require the .NET 11 runtime. Each CI runner uses a temporary Android signing key, so APKs from different runs may not install over one another. After both jobs pass on `main`, GitHub Pages serves the tested contents of `artifacts/web/wwwroot/` at `/reader/`.

| Command | Requirements and output |
| --- | --- |
| `make build` / `make run` | Build / launch the desktop app on Linux or Windows. On Windows without Make, run `dotnet run --project src/Pace.Desktop` in the repository root. |
| `make publish-linux` / `make publish-windows` | Publish a framework-dependent .NET 11 build to `artifacts/linux-x64/` or `artifacts/win-x64/`. Override `RID=linux-arm64` or `RID=win-arm64` for ARM64. The Windows target requires Windows 10 version 2004 or newer. |
| `make web` | `dotnet workload install wasm-tools`, Python 3. Open **http://localhost:5235/**. |
| `make publish-web` | In `artifacts/web/`, run `dotnet Pace.Web.dll` with the ASP.NET Core 11 runtime for the app and Stanford endpoint. For static-only hosting, serve `wwwroot/` over HTTP(S), including `.wasm` as `application/wasm` and `.dat` as `application/octet-stream`. Serve `.br`/`.gz` variants with matching `Content-Encoding` when available. |
| `make android` | `dotnet workload install android`, JDK 21, Android SDK `platforms;android-37.0`, `build-tools;37.0.0`, `platform-tools`, `JAVA_HOME` and `ANDROID_HOME`. Runs on an attached device or emulator. Minimum API 24. |
| `make apk CONFIG=Release` | Builds `src/Pace.Android/bin/Release/net11.0-android/app.pace.reader-Signed.apk` for local installation. Use your own signing configuration for distribution. |
| `make preview-apk` | Builds `artifacts/android/Pace-Preview.apk` as **Pace Preview** (`app.pace.reader.preview`) with its own settings, so you can keep the usual app installed. |
| `make workloads` / `make check` | Install both optional .NET workloads / build the entire solution and run its tests. |
| `make test` | All xUnit tests. `make unit`, `make integration` and `make e2e` select individual suites. E2E drives the real Avalonia controls with Skia in a headless window. No emulator, display server, API key or live dictionary required. |
| `make browser-install` / `make browser-e2e` | Optional Playwright Chromium installation / test the published WebAssembly build on a temporary loopback server. An existing Chromium can be selected with `CHROMIUM_PATH`. On NixOS set `PLAYWRIGHT_NODEJS_PATH` to a native Node executable as well. |
| `make bench` | Run the [BenchmarkDotNet suite](benchmarks/Pace.Benchmarks/Program.cs) in Release. Use `FILTER='*Parse*'` or `BENCH_ARGS=''` for a longer run. See [performance notes](benchmarks/README.md). |
| `make bench-phrases` / `make bench-phrases-web` | Compare short phrases off and on with a [real Wikipedia article and novel](benchmarks/README.md#short-phrases-on-real-documents). Set `PACE_CORPORA` to the folder containing both files. |

`src/Pace.Core` handles link import, segmentation, navigation, timing, language inference, sensor filtering and settings. `src/Pace` holds the shared UI and render-aware clock. The three client hosts supply platform lifetimes, settings and sensor adapters. `src/Pace.Web` serves the browser build. The SDK selects its stable C# version from `net11.0`; `global.json` permits newer stable .NET 11 SDK feature bands.

## Data and assets

The link reader uses [AngleSharp](https://github.com/AngleSharp/AngleSharp) ([MIT](src/Pace/Assets/Licenses/AngleSharp-MIT.txt)) to parse HTML and [Markdig](https://github.com/xoofx/markdig) ([BSD-2-Clause](src/Pace/Assets/Licenses/Markdig-BSD.txt)) to process Markdown.

The small local model uses ranked two- and three-letter sequences for English, German, French, Spanish, Italian, Dutch, Norwegian, Portuguese, Danish and Swedish, plus script heuristics for Russian, Korean, Japanese and Chinese. `make profiles` regenerates the checked-in data from [NTextCat Core14 0.3.65](https://www.nuget.org/packages/NTextCat/0.3.65) ([MIT](src/Pace/Assets/Licenses/NTextCat-MIT.txt)). This is a separate maintenance step; normal builds use the embedded model.

[Inter](https://rsms.me/inter/), [Newsreader](https://github.com/productiontype/Newsreader), [Lexend](https://github.com/googlefonts/lexend) and [OpenDyslexic](https://github.com/antijingoist/opendyslexic) are distributed under the [SIL Open Font License](src/Pace/Assets/Fonts/). The title uses a static Newsreader instance (optical size 42, weight 550).
