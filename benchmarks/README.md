# Measuring Pace

Run `make bench` from the repository root with the .NET 11 SDK. This runs BenchmarkDotNet in Release with memory diagnostics, three warmups and three measured iterations in isolated processes. Use `make bench BENCH_ARGS=''` for the standard, longer statistical job, or `make bench FILTER='*Draw*'` for the Skia cases. Results go to `BenchmarkDotNet.Artifacts/results/`. The benchmark project uses the 0.16 preview for .NET 11 process isolation; no app project depends on it.

## What to look at

- **Load:** parse 1,000 repetitions of a two-line paragraph or a line of code. Input creation is outside the measurement. A token is a range in the original string; the lexer uses spans and generated regexes rather than a `Match` and a string for every piece.
- **Playback:** one result per token, averaged over a 1,000-token walk including dwell, focal letter, navigation state and advancement. The active sentence is tracked until its last word. No GUI or waiting is involved here.
- **Review:** select an excerpt around a token well into a book. `Language` measures local classification of one paragraph, excluding cold initialization, HTTP and dictionary rendering. `Motion` measures a single rotation/acceleration update, excluding device callbacks.
- **Drawing:** real Skia drawing to a 360 × 112 offscreen surface. `DrawWord` cycles through nine recurring tokens. `DrawVaried` cycles through 256 distinct strings, exceeding the 128-entry shaped-word cache. Both include display string creation. The cache is released on document change, typography change or detach. These benchmarks don't measure display scan-out or physical sensor latency.

## Example measurements

One short run on Linux x64, Intel Core Ultra 5 125H, .NET 11.0.0, SDK 11.0.100. Medians are indicative, not portable thresholds. Allocations are managed bytes per operation, not peak resident memory.

| Case | Median | Allocated |
| --- | ---: | ---: |
| ParseText | 2.22 ms | 269,002 B |
| ParseCode | 883 µs | 312,840 B |
| Playback | 56 ns | 0 B at reported precision |
| PausedExcerpt | 30 ns | 0 B |
| Language | 2.09 µs | 0 B |
| Motion | 3 ns | 0 B |
| DrawWord | 13.3 µs | 196 B |
| DrawVaried | 27.8 µs | 6,387 B |

The drawing cases were remeasured after switching to the visible glyph outline for alignment. Early in-process allocation baselines on the same machine were 1,867,074 B for prose, 11,690,862 B for code, 48 B per playback step and 111,168 B per language lookup. The benchmark runner changed to support isolated .NET 11 processes, so wall-clock comparisons across those runs would be misleading. Compact profiles also reduced the published `Pace.Core` WebAssembly resource from about 2.5 MiB to 127 KiB before HTTP compression.

## A slow frame must not consume a word

The invariant matters more than peak throughput: **one drawn word → one full dwell → at most one advance**. `FocusWord.Render` records a one-shot draw marker after the glyphs. The marker is invoked when the compositor actually replays the draw list. It waits for that composition batch's `Rendered` task and returns to the UI dispatcher. Only then does `ReaderView` arm a single dwell. Pauses, seeks and document changes invalidate older notifications by revision, even for repeated words. A late timer never catches up to a wall-clock word index.

`make e2e` includes a test that withholds the word surface for multiple intervals, restores it and pauses between repeated words. On underpowered hardware, delivered WPM can be lower than the slider. A compositor acknowledgement is the last portable signal available to the app; it cannot prove physical display scan-out or that a window was unobscured.
