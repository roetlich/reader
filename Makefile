.DEFAULT_GOAL := help
.PHONY: help build build-all run web android apk preview-apk publish-linux publish-windows publish-web workloads restore test unit integration e2e browser-install browser-e2e bench check-corpora bench-phrases bench-phrases-web check format profiles clean

DOTNET ?= dotnet
CONFIG ?= Debug
FLAGS ?=
BENCH_ARGS ?= --job short
FILTER ?= *

SOLUTION := Pace.slnx
DESKTOP := src/Pace.Desktop
WEB := src/Pace.Web
ANDROID := src/Pace.Android
TESTS := tests/Pace.Tests
BENCHMARKS := benchmarks/Pace.Benchmarks

help: ## List targets (override CONFIG, DOTNET, FLAGS, FILTER or BENCH_ARGS)
	@awk 'BEGIN {FS = ":.*## "} /^[[:alnum:] -]+:.*## / {printf "  %-24s %s\n", $$1, $$2}' $(firstword $(MAKEFILE_LIST))

build: ## Build the native desktop app and shared libraries
	$(DOTNET) build $(DESKTOP) -c $(CONFIG) $(FLAGS)

build-all: ## Build every host, test and benchmark
	$(DOTNET) build $(SOLUTION) -c $(CONFIG) $(FLAGS)

run: ## Launch the desktop reader
	$(DOTNET) run --project $(DESKTOP) -c $(CONFIG) $(FLAGS)

web: ## Run WebAssembly on http://localhost:5235
	$(DOTNET) run --project $(WEB) -c $(CONFIG) $(FLAGS)

android: ## Run on a connected device or emulator
	$(DOTNET) build $(ANDROID) -c $(CONFIG) -t:Run $(FLAGS)

apk: ## Build a standalone APK including all managed assemblies
	$(DOTNET) build $(ANDROID) -c $(CONFIG) -p:EmbedAssembliesIntoApk=true $(FLAGS)

preview-apk: ## Build the experimental reader for installation alongside Pace
	# Isolate the generated manifest too: Android incremental builds can reuse the regular app ID.
	$(DOTNET) build $(ANDROID) -c Release --artifacts-path artifacts/preview -p:ApplicationId=app.pace.reader.preview -p:ApplicationTitle="Pace Preview" $(FLAGS)
	mkdir -p artifacts/android
	cp artifacts/preview/bin/Pace.Android/release/app.pace.reader.preview-Signed.apk artifacts/android/Pace-Preview.apk

publish-linux: RID ?= linux-x64
publish-windows: RID ?= win-x64
publish-linux publish-windows: ## Publish a desktop build (override RID for ARM64)
	$(DOTNET) publish $(DESKTOP) -c Release -r $(RID) --no-self-contained -o artifacts/$(RID) $(FLAGS)

publish-web: ## Publish the web host and standalone WebAssembly assets under artifacts/web
	$(DOTNET) publish $(WEB) -c Release -o artifacts/web $(FLAGS)

workloads: ## Install the Android and WebAssembly SDK workloads
	$(DOTNET) workload install android wasm-tools

restore: ## Restore dependencies for the entire solution
	$(DOTNET) restore $(SOLUTION) $(FLAGS)

unit integration e2e: ## Run a single suite by name
	$(DOTNET) test $(TESTS) -c $(CONFIG) --filter 'Category=$@' $(FLAGS)

test: ## Run all tests without an emulator, a display server or a network service
	$(DOTNET) test $(TESTS) -c $(CONFIG) $(FLAGS)

browser-install: ## Install Playwright Chromium (or set CHROMIUM_PATH to an installed Chromium)
	$(DOTNET) run --file tests/BrowserSmoke.cs -- install

browser-e2e: publish-web ## Exercise the published WebAssembly build in Chromium
	$(DOTNET) run --file tests/BrowserSmoke.cs -- "$(CURDIR)/artifacts/web/wwwroot"

bench: ## Measure speed and allocations; e.g. make bench FILTER='*Playback*'
	$(DOTNET) run -c Release --project $(BENCHMARKS) -- --filter '$(FILTER)' --join $(BENCH_ARGS)

check-corpora:
	@test -f "$(PACE_CORPORA)/article.html" && test -f "$(PACE_CORPORA)/novel.txt" || { echo 'Set PACE_CORPORA to a directory with article.html and novel.txt'; exit 1; }

bench-phrases: check-corpora ## Compare grouping on/off using article.html and novel.txt in PACE_CORPORA
	PACE_CORPORA="$(abspath $(PACE_CORPORA))" $(DOTNET) run -c Release --project $(BENCHMARKS) -- --filter '*PhraseBenchmarks*' --join $(BENCH_ARGS)

bench-phrases-web: check-corpora publish-web ## Measure import, first playback, late hold and resume in Chromium (set PACE_CORPORA)
	$(DOTNET) run --file benchmarks/BrowserPhrases.cs -- "$(CURDIR)/artifacts/web/wwwroot" "$(PACE_CORPORA)"

check: build-all ## Build all hosts and run tests
	$(DOTNET) test $(TESTS) -c $(CONFIG) --no-build $(FLAGS)

format: ## Apply .NET formatting to the solution
	$(DOTNET) format $(SOLUTION) $(FLAGS)

profiles: ## Rebuild the compact local language model from the pinned NTextCat profiles
	$(DOTNET) run --file tools/BuildProfiles.cs

clean: ## Clean the selected solution configuration
	$(DOTNET) clean $(SOLUTION) -c $(CONFIG) $(FLAGS)
