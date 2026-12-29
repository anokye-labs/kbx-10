# Spike: native KBX-10 runtime

**Throwaway code.** It gathers evidence for
[kbexplorer#141](https://github.com/anokye-labs/kbexplorer/issues/141) and the
[runtime proposal](https://github.com/anokye-labs/kbexplorer/blob/main/docs/decisions/kbx10-native-runtime.md),
which is not accepted yet. It is not the start of the product and not an Engine contract.

```mermaid
flowchart LR
  subgraph P["One signed test MSIX"]
    UI["app/<br/>WinUI 3, .NET 10"] <-->|"JSON-RPC over stdio"| H["engine-host/<br/>Node, throwaway"]
    H --> E["Published Engine 0.2.2"]
    H --> F["Generated fixture<br/>10,000 nodes, 50,000 relationships"]
    H --> S["kbexplorer's public content<br/>578 nodes, 1,226 relationships"]
  end
  T["scripts/<br/>offline Windows Sandbox"] -->|"keys, UI Automation"| UI
```

## What it looks like

A native map and a native reading view, on the same content as the
[web version](https://anokye-labs.github.io/kbexplorer-template/). There is no web view.

![A topic with 49 related items: a list on the left and, on the right, a map with icons, names and lines](evidence/map-2882d24.png)

![A formatted page with a heading, inline code, a link and a code block, above a row of related items](evidence/reading-2882d24.png)

The map draws up to 40 items in full, as the web version does, and the rest as dots. Names are
shown only where they fit. The list names every item, up to the limit of 500 in one view.

**What the web version has and this does not:** a search screen, cards, filters, zoom, themes,
pictures and diagrams. GitHub issues, pull requests, people and Wikipedia pages are not loaded.

## Run it

You need Windows 11 Pro or Enterprise with Windows Sandbox and the `wsb` command, PowerShell 7,
the .NET 10 SDK, Node 26 and WinApp CLI 0.9.

```powershell
npm ci --prefix engine-host; npm test --prefix engine-host
```

```powershell
pwsh scripts/build.ps1
```

```powershell
pwsh scripts/test-in-sandbox.ps1 -Script guest-showcase; pwsh scripts/test-in-sandbox.ps1
```

The first script checks the map and reading view on the public content, in about 2 minutes. The
second holds the main checks on the fixture, in about 4 minutes. The Sandbox has no network, and it
is removed at the end. The build downloads the public content at a fixed commit. It also creates a test signing certificate and removes it from your certificate store afterwards.
The certificate is trusted only inside the Sandbox. A copy stays in `artifacts/`, which Git
ignores. Never use it for anything else.

## Read the results with care

- **Not representative hardware.** The recorded runs used a fast workstation and a remote
  display. They are not acceptance results.
- **Checks and gates are separate.** Checks pass or fail on behavior. Performance numbers are
  listed beside the approved limits and never decide a pass.
- **Map names are 24 px.** The approved limit for primary labels is 36 px. The list meets it, but the
  map does not. Larger names would mean fewer names.
- **Not tested:** 1080p at 60 Hz, viewing distance, contrast, screen reader, pointer or remote,
  suspend and resume, update and rollback, long sessions, participants.
- **Do not load real knowledge.** Restricted text can get through
  ([engine#66](https://github.com/anokye-labs/kbexplorer-engine/issues/66),
  [engine#70](https://github.com/anokye-labs/kbexplorer-engine/issues/70)). Two host tests are
  marked as expected failures for this.

## What the published Engine does not offer yet

The spike had to fill these gaps itself. A product should not.

| Gap | What the spike does |
|---|---|
| No function turns a manifest's raw configuration into a config | `make-showcase.mjs` reads the title and topic colors itself |
| Relation names are published, but not their labels, colors or line styles | `Look.cs` copies the web version's table |
| Safe text is published as HTML, which native controls cannot show | `Reader.cs` parses the raw Markdown |
| `related()` returns the top 12 only, and its result does not say so | The host adds the rest from `neighbors()` |
| A number as a topic name stops the whole load, and an item with a number as its `id` cannot be opened ([engine#74](https://github.com/anokye-labs/kbexplorer-engine/issues/74)) | Nothing. Neither is handled |

## Evidence

`evidence/` holds the test output.

- `run-2882d24.txt` and `run-2882d24-showcase.txt` are this code: 28 of 28 main checks and 20 of 20
  checks on the public content. In the second file, ignore the `close` times and the largest `focus`
  time. Keys that scroll or step back start those timers too, and they run until the next real move
  or close.
- `run-4aed7b9.txt` is from before the native map and reading view: 25 of 25.
- The two files named after `bba5474` and `f8f3c9a` come from before this code moved here, so those
  commits are not in this repository. They show the longest navigation frame before (514 ms) and
  after (55 ms) one performance fix.

The richer map costs time. On a 500-item topic the longest navigation frame went from 52 ms to
106 ms, on a very fast workstation. Following a relationship took 83 ms at p95 in this run, and
between 78 and 102 ms in earlier runs of the new map. The limit is 100 ms, so expect a slower mini-PC
to miss it without more work.
