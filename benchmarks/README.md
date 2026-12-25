# Measuring Pace

Run `make bench` from the repository root with the .NET 11 SDK. This runs BenchmarkDotNet in Release with memory diagnostics, three warmups and three measured iterations in isolated processes. Use `make bench BENCH_ARGS=''` for the standard, longer statistical job, or `make bench FILTER='*Draw*'` for the Skia cases. Results go to `BenchmarkDotNet.Artifacts/results/`. The benchmark project uses the 0.16 preview for .NET 11 process isolation; no app project depends on it.

## What to look at

- **Parse:** 1,000 repetitions of a two-line paragraph or a line of code. Input creation is outside the measurement. Eight-byte tokens point into one immutable string. The scanner can yield between words or lexemes without changing sentence or line boundaries.
- **Import:** `make bench FILTER='*Import*'` tries a multilingual paste, mixed code and prose, a two-year UTF-8 journal with BOM and CRLF, an HTML article and a Markdown README. The book is a seekable memory stream. HTTP responses come from local fixtures, so these include extraction and tokenization but exclude the network, editor and file picker. Warmed array-pool buffers can be reused.
- **Playback:** one result per token over a 1,000-token walk including session creation, adaptive dwell calculation, focal letter, navigation state and advancement. The schedule balances up to 32 tokens at a time. There is no GUI or waiting in this case.
- **Interaction:** `make bench FILTER='*InteractionBenchmarks*'` sends touch input to a 390 × 844 headless Avalonia window. Each press and release pumps layout and real Skia drawing. Results are per tap, averaging next/previous, faster/slower or open/close; hold/release is one press and release before the first dwell expires. The settings store serializes to memory. Timings exclude device input latency, display scan-out, physical storage and waiting for button transitions.
- **Review:** select an excerpt around a token well into a book. `Language` measures local classification of one paragraph, excluding cold initialization, HTTP and dictionary rendering. `Motion` measures a single rotation/acceleration update, excluding device callbacks.
- **Drawing:** real Skia drawing to a 360 × 112 offscreen surface. `DrawWord` cycles through nine recurring tokens. `DrawVaried` cycles through 256 distinct strings, exceeding the 128-entry shaped-word cache. Both include display string creation. The cache is released on document change, typography change or detach. These benchmarks don't measure display scan-out or physical sensor latency.

## Example measurements

The UTF-8 journal opened **3.2× faster with 70% less managed allocation**. Reusing paused prose runs cut allocation by 61% for a sentence jump and 70% for a hold/release. Tapping a speed button took about the same time. A drag now previews every tick and writes settings just once on release.

Before: `8b92940` with the benchmark files from `0369c05`. After: `58c08ae`. Same Linux x64 machine (Intel Core Ultra 5 125H), .NET 11.0.0, SDK 11.0.100, BenchmarkDotNet short job, CPU affinity `1,3,6`. Before cases ran in groups, after in one `taskset -c 1,3,6 make bench` invocation. Three measured iterations make the medians indicative; small differences can be noise. Managed bytes per operation are rounded from the GC totals and exclude native memory and buffers retained by pools. These are not peak memory figures.

| Case | Median before | Median after | Bytes before | Bytes after |
| --- | ---: | ---: | ---: | ---: |
| ParseText | 1.894 ms | 282 µs | 269,076 | 211,446 |
| ParseCode | 853 µs | 560 µs | 312,914 | 213,359 |
| PasteUnicode | 11.66 µs | 2.89 µs | 4,120 | 1,264 |
| PasteMixedCode | 5.43 µs | 3.48 µs | 2,648 | 2,176 |
| OpenUtf8Book | 6.842 ms | 2.166 ms | 4,115,286 | 1,237,014 |
| OpenWebArticle | 162.9 µs | 107.3 µs | 182,435 | 152,791 |
| OpenMarkdownReadme | 83.3 µs | 69.3 µs | 92,813 | 84,905 |
| JumpSentence | 5.57 ms | 5.32 ms | 148,513 | 58,494 |
| HoldAndRelease | 5.77 ms | 5.62 ms | 146,412 | 43,592 |
| ChangeSpeed | 4.87 ms | 4.95 ms | 46,263 | 46,427 |
| ToggleSettings | 8.20 ms | 5.75 ms | 145,304 | 93,075 |
| Playback | 42.4 ns | 48.9 ns | 0.040 | 0.336 |
| DrawWord | 13.1 µs | 12.8 µs | 196 | 196 |
| DrawVaried | 27.3 µs | 26.6 µs | 6,387 | 6,387 |

Balancing the requested average adds about 6.5 ns per token in the playback walk. The allocation is 336 bytes **once per session** including the reusable timing window, divided by 1,000 steps. Other current medians: paused excerpt 28.6 ns, language detection 1.98 µs and motion filter 2.2 ns, each with zero managed allocation reported.

## Browser responsiveness

An additional Playwright spot check compared the deployed `b4d25fc` build with the local `58c08ae` publish in Chromium, software canvas, 390 × 844 CSS pixels at 2.625× density. The app was already running. Each row is the second import in the tab, timed from starting the interaction to a painted reading control, including automatic confirmation for paste and link dialogs. The last two columns are the longest main-thread tasks observed over that interval with `PerformanceObserver`.

| Input | Before | After | Longest before | Longest after |
| --- | ---: | ---: | ---: | ---: |
| 3,000,000-character UTF-8 file | 2,073 ms | 635 ms | 934 ms | 205 ms |
| 24,000-character clipboard paste | 1,242 ms | 243 ms | 675 ms | 56 ms |
| Wikipedia *Plato*, 595,547-byte local HTML response | 695 ms | 807 ms | 270 ms | 58 ms |

The file and paste used repeated prose with curly quotes and CRLF paragraph breaks. The file went from 3,058 browser Blob slices to 96. The longest remaining task for that file preceded the first slice, during file selection. For the article the tradeoff went the other way: streaming and yielding took longer overall, but let the browser paint and handle cancellation during parsing. These single observations include automation overhead and vary with machine load. `make browser-e2e` checks the published app's behavior without asserting machine-specific timing limits.

## A slow frame must not consume a word

The invariant matters more than peak throughput: **one drawn word → one full dwell → at most one advance**. `FocusWord.Render` records a one-shot draw marker after the glyphs. The marker is invoked when the compositor actually replays the draw list. It waits for that composition batch's `Rendered` task and returns to the UI dispatcher. Only then does `ReaderView` arm a single dwell. Pauses, seeks and document changes invalidate older notifications by revision, even for repeated words. A late timer never catches up to a wall-clock word index.

`make e2e` includes a test that withholds the word surface for multiple intervals, restores it and pauses between repeated words. On underpowered hardware, delivered WPM can be lower than the slider. A compositor acknowledgement is the last portable signal available to the app; it cannot prove physical display scan-out or that a window was unobscured.
