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
  end
  T["scripts/<br/>offline Windows Sandbox"] -->|"keys, UI Automation"| UI
```

## Run it

You need Windows 11 Pro or Enterprise with Windows Sandbox and the `wsb` command, PowerShell 7,
the .NET 10 SDK, Node 26 and WinApp CLI 0.9.

```powershell
npm ci --prefix engine-host; npm test --prefix engine-host
```

```powershell
pwsh scripts/build.ps1; pwsh scripts/test-in-sandbox.ps1
```

The Sandbox test takes about 5 minutes. It has no network, and it is removed at the end. The
build creates a test signing certificate and removes it from your certificate store afterwards.
The certificate is trusted only inside the Sandbox. A copy stays in `artifacts/`, which Git
ignores. Never use it for anything else.

## Read the results with care

- **Not representative hardware.** The recorded runs used a fast workstation and a remote
  display. They are not acceptance results.
- **Checks and gates are separate.** Checks pass or fail on behavior. Performance numbers are
  listed beside the approved limits and never decide a pass.
- **Not tested:** 1080p at 60 Hz, viewing distance, contrast, screen reader, pointer or remote,
  suspend and resume, update and rollback, long sessions, participants.
- **Do not load real knowledge.** Restricted text can get through
  ([engine#66](https://github.com/anokye-labs/kbexplorer-engine/issues/66),
  [engine#70](https://github.com/anokye-labs/kbexplorer-engine/issues/70)). Two host tests are
  marked as expected failures for this.

`evidence/` holds the test output. `run-4aed7b9.txt` is this code, tested from this repository:
25 of 25 checks passed. The two files named after commits `bba5474` and `f8f3c9a`
come from before this code moved here, so those commits are not in this repository. They show
the longest navigation frame before (514 ms) and after (55 ms) one performance fix.
