# The Engine inside a .NET program

**Throwaway checks for [kbexplorer#141](https://github.com/anokye-labs/kbexplorer/issues/141), not product code.** They
are the evidence behind the KBX-10 design in [kbexplorer#173](https://github.com/anokye-labs/kbexplorer/pull/173), which
is waiting for the owner to accept it.

They answer one question: can KBX-10 run the published Engine inside the app, without Node, and get the same graph?
**Yes, in a small .NET console program on a fast desktop.** Nothing here was run in the KBX-10 app, in a package, in
Windows Sandbox or on a mini-PC.

## Run it

Needs Windows x64, Node, the .NET 10 SDK or later, git and a network connection. It takes about half a minute and changes nothing
outside this folder.

```powershell
pwsh ./run.ps1
```

To compare the published Engine with a newer build, add `-EngineCheckout <built kbexplorer-engine folder>`.

## What it checks

| Check | Result on 2026-12-30, in [results.txt](results.txt) |
|---|---|
| Engine 0.2.5 in .NET gives the same graph as in Node | Byte for byte, for 578 items of KBX's own content and for 10,000 generated ones |
| A manifest written by Engine 0.1.1, which `kbx` 0.2.1 uses | Leads to the same graph |
| Engine `main` at `b823e0d` (0.2.7, not released) | Same items and links. Only blank lines differ, in 4 pages |
| Reading a finished graph and finding neighbors without the Engine | Same answers as the Engine's `subgraph()`, under 1 ms |
| A custom provider beside the Engine | Its item is in the graph |
| A stuck script, and a memory limit set by the app | Both stop, and the app keeps running |
| V8's own memory limit | Ends the whole process. The design has to contain this |

## Read these with care

- **Wikipedia is live, and the Engine can miss articles without a message.** The content names 18. In this program .NET
  always got 18, but Node sometimes got 12 or 17. Then the two graphs differ, and the check prints `False`. The cause was
  not found.
- **Live GitHub allows 60 requests an hour without sign-in.** Past that, the Engine returns an empty or smaller graph
  instead of an error ([engine#77](https://github.com/anokye-labs/kbexplorer-engine/issues/77)). An earlier run on the same
  day, with Engine 0.2.2, read 9 items of this repository with 13 requests.
- **Times vary with what else the desktop is doing.** `subgraph()` on the large set took 96 to 116 ms at p95 in one session
  and 19 to 35 ms in a later one, with the same program. Do not judge the product's limits from these.
- **Restricted labels:** Engine 0.2.5 still puts the text of some labeled documents in the graph. `restricted-text.mjs`
  shows which. KBX's own content has no such labels.

## Files

- `make-graphs.mjs`: builds the sets and the expected graphs in Node.
- `entry.mjs`, `no-files.mjs`: what is bundled with the Engine for .NET.
- `dotnet/Program.cs`: the .NET side. It uses [ClearScript](https://github.com/ClearFoundry/ClearScript) 7.5.1.1.
- `compare-engines.mjs`, `restricted-text.mjs`, `custom-provider.mjs`: the smaller checks.
