# Runs one guest script against the packaged app in a fresh, offline Windows Sandbox. Stops only the Sandbox it started.
# guest.ps1 holds the main checks. guest-showcase.ps1 checks the map and reading view on kbexplorer's public content. guest-follow.ps1 only measures.
param([ValidateSet('guest', 'guest-showcase', 'guest-follow')][string]$Script = 'guest')
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot; $in = "$root\artifacts\in"; $out = "$root\artifacts\out-$Script"
if (@((wsb list --raw | ConvertFrom-Json).WindowsSandboxEnvironments).Where({ $_ }).Count) { throw 'A Windows Sandbox is already running. Not touching it.' }
Remove-Item $in, $out -Recurse -Force -ErrorAction Ignore; New-Item $in, $out -ItemType Directory | Out-Null
$build = Get-Content "$root\artifacts\build.json" -Raw | ConvertFrom-Json
if ($build.msixSha256 -ne (Get-FileHash "$root\artifacts\kbx10-spike.msix").Hash) { throw 'The package is not the one build.ps1 described. Build again.' }
# The checks can change without a rebuild, so say which version of them ran.
$build | Add-Member tests ([ordered]@{ commit = git -C $root rev-parse HEAD; uncommittedChanges = [bool](git -C $root status --porcelain -- .); script = $Script; scriptSha256 = (Get-FileHash "$PSScriptRoot\$Script.ps1").Hash; librarySha256 = (Get-FileHash "$PSScriptRoot\guest-lib.ps1").Hash })
$build | ConvertTo-Json | Set-Content "$in\build.json"
Copy-Item "$root\artifacts\kbx10-spike.msix", "$PSScriptRoot\$Script.ps1", "$PSScriptRoot\guest-lib.ps1" $in
# Only the public certificate enters the Sandbox. Nothing is trusted on this computer.
$sig = Get-AuthenticodeSignature "$in\kbx10-spike.msix"; [IO.File]::WriteAllBytes("$in\test.cer", $sig.SignerCertificate.Export('Cert'))
$inXml = [Security.SecurityElement]::Escape($in); $outXml = [Security.SecurityElement]::Escape($out)
$config = "<Configuration><Networking>Disable</Networking><VGpu>Enable</VGpu><ClipboardRedirection>Disable</ClipboardRedirection><AudioInput>Disable</AudioInput><VideoInput>Disable</VideoInput><MappedFolders><MappedFolder><HostFolder>$inXml</HostFolder><SandboxFolder>C:\kbx\in</SandboxFolder><ReadOnly>true</ReadOnly></MappedFolder><MappedFolder><HostFolder>$outXml</HostFolder><SandboxFolder>C:\kbx\out</SandboxFolder><ReadOnly>false</ReadOnly></MappedFolder></MappedFolders></Configuration>"
$id = (wsb start --raw --config $config | ConvertFrom-Json).Id
if (-not $id) { throw 'Windows Sandbox did not start' }
try {
  wsb exec --id $id -r System -c 'certutil -addstore TrustedPeople C:\kbx\in\test.cer' | Out-Null
  Start-Process wsb.exe -ArgumentList "connect --id $id" -WindowStyle Hidden # piping it would wait until the Sandbox window closes
  $limit = (Get-Date).AddMinutes(7); $started = $false
  while (-not $started -and (Get-Date) -lt $limit) {
    Start-Sleep -Seconds 2
    wsb exec --id $id -r ExistingLogin -c 'cmd /c echo ready > C:\kbx\out\login.txt' 2>&1 | Out-Null; $started = Test-Path "$out\login.txt"
  }
  if (-not $started) { throw 'The Sandbox user session never became available' }
  $limit = (Get-Date).AddMinutes(7) # a slow start must not use up the time for the checks
  $run = Start-ThreadJob { wsb exec --id $using:id -r ExistingLogin -c "powershell -NoProfile -ExecutionPolicy Bypass -File C:\kbx\in\$using:Script.ps1" 2>&1 }
  while (-not (Test-Path "$out\done.txt") -and (Get-Date) -lt $limit) { Start-Sleep -Milliseconds 500 }
  $late = -not (Test-Path "$out\done.txt"); if ($late) { "Timed out. $(Receive-Job $run)" }
} finally { wsb stop --id $id | Out-Null }
if (-not (Test-Path "$out\results.json")) { throw 'No results were written' }
$r = Get-Content "$out\results.json" -Raw | ConvertFrom-Json
$r.checks | ForEach-Object { "$(if ($_.pass) { 'PASS' } else { 'FAIL' })  $($_.name)  [$($_.detail)]" }
'', 'Approved gates (this Sandbox is not the reference device, so these are not acceptance results):'
$r.gates | Format-Table | Out-String -Width 200
$r.facts | ConvertTo-Json -Depth 6
if ($late -or -not $r.finished -or $r.checks.Where({ -not $_.pass })) { exit 1 }
