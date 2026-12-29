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

![A topic with 49 related items: a list on the left and, on the right, a map with icons, names and lines](evidence/map-9a1247c.png)

![A formatted page with a heading, inline code, a link and a code block, above a row of related items](evidence/reading-9a1247c.png)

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
second holds the main checks on the fixture, in about 5 minutes. The Sandbox has no network, and it
is removed at the end. To time each stage of following a relationship, use `-Script guest-follow`.

The build downloads the public content at a fixed commit. It also creates a test signing certificate
and removes it from your certificate store afterwards. The certificate is trusted only inside the
Sandbox. A copy stays in `artifacts/`, which Git ignores. Never use it for anything else.

## Read the results with care

- **Not representative hardware.** The recorded runs used a fast workstation and a remote
  display. They are not acceptance results.
- **Checks and gates are separate.** Checks pass or fail on behavior. Performance numbers are
  listed beside the approved limits and never decide a pass.
- **Some text is smaller than the approved limits** of 36 px for primary labels and 48 px for
  headings. Map names are 24 px, buttons in the reading view are 30 to 32 px, and headings inside the
  text are 35 to 46 px. Larger map names would mean fewer names.
- **Not tested:** 1080p at 60 Hz, viewing distance, contrast, screen reader, pointer or remote,
  suspend and resume, update and rollback, long sessions, participants.
- **The spike adds no access rules.** It uses only public and generated content. The Engine has an
  `access` setting for single items, and it misses two ways of writing it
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
| `subgraph()` reads the whole graph on every call, about 15 ms here ([engine#97](https://github.com/anokye-labs/kbexplorer-engine/issues/97)) | `nearby.mjs` builds an index once and passes on only the part that matters |
| `related()` returns the top 12 only, and its result does not say so | The host adds the rest from `neighbors()` |
| A number as a topic name stops the whole load, and an item with a number as its `id` cannot be opened. From reading the code, a topic that includes such an item fails too ([engine#74](https://github.com/anokye-labs/kbexplorer-engine/issues/74)) | Nothing. Neither is handled |

## Evidence

`evidence/` holds the test output.

- `run-9a1247c.txt` and `run-9a1247c-repeat.txt` are two runs of the main checks on this code: 31 of
  31 each time.
- `run-9a1247c-showcase.txt` is the public content on this code: 21 of 21. Ignore its `close` times
  and its largest `focus` time. Keys that scroll or step back start those timers too, and they run
  until the next real move or close.
- `host-tests-9a1247c.txt` has the host tests: 17 pass and 2 are expected failures.
- The three `follow-stages` files show where the time of a followed relationship goes, before the
  index and on two versions with it.
- `runs-with-index-earlier-versions.txt` has three runs of the main checks on two earlier versions
  with the index. In the last one, one of 110 presses of Down did not move the focus. The cause is not
  known.
- `runs-new-map-earlier-versions.txt` has seven runs on earlier versions of the new map, before the
  index.
- `run-4aed7b9.txt` is from before the native map and reading view: 25 of 25.
- The two files named after `bba5474` and `f8f3c9a` come from before this code moved here, so those
  commits are not in this repository. They show the longest navigation frame before (514 ms) and
  after (55 ms) one performance fix.

### How long it takes to follow a relationship

The limit is 100 ms at p95.

| Measured | Before the index | With the index |
|---|---|---|
| Main checks, to a small topic | 78 to 187 ms over seven runs, three of them over | 50 to 72 ms over five runs |
| Stage timing, to a topic with 89 items | 115 and 125 ms | 90 to 99 ms over three launches |
| Stage timing, to a topic with 500 items | not measured | 95 ms in one launch |

The index cut the Engine's part from about 23 ms to 3 ms for the topic with 89 items. The largest
part left is about 40 to 45 ms from the end of the update to the next frame. That includes drawing
and waiting for the Sandbox display, which runs near 30 Hz. Several of the slowest steps also contain
a memory cleanup pause of 10 to 20 ms.

So larger topics are inside the limit here with almost no room, and one step to the topic with 500
items took 250 ms. Two of the earlier runs, at 187 and 150 ms, are not fully explained. The host is a
shared desktop with other programs running.

The longest navigation frame on a 500-item topic was 97 to 159 ms over all twelve runs with the new
map. It was 52 ms in the last run before it. Expect a mini-PC to be slower than this workstation.
