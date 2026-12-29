# Builds the app with Node, the bridge, the published Engine and the fixture in one signed test package.
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot; $app = "$root\app"; $payload = "$app\payload"; $out = "$root\artifacts"
function Assert-Exit([string]$Step) { if ($LASTEXITCODE -ne 0) { throw "$Step failed with exit code $LASTEXITCODE" } }
Remove-Item $payload, $out -Recurse -Force -ErrorAction Ignore
New-Item $payload, $out -ItemType Directory -Force | Out-Null
Copy-Item "$root\engine-host\host.mjs", "$root\engine-host\nearby.mjs", "$root\engine-host\package.json", "$root\engine-host\package-lock.json" $payload
Copy-Item (Get-Command node.exe).Source "$payload\node.exe"
# Build tools install at the same time as what goes into the package.
$tools = "$root\engine-host"; $installing = Start-ThreadJob { npm ci --prefix $using:tools --ignore-scripts --no-audit --no-fund --loglevel=error; if ($LASTEXITCODE) { throw 'npm ci for the build tools failed' } }
npm ci --prefix $payload --omit=dev --ignore-scripts --no-audit --no-fund --loglevel=error; Assert-Exit 'npm ci'
Receive-Job $installing -Wait -AutoRemoveJob
node "$root\engine-host\make-fixture.mjs" "$payload\fixture.json"; Assert-Exit 'fixture'
# The second set is kbexplorer's own public content at a fixed commit, so the native app can be compared with the web version.
$showcase = '288e3805a1eafd76acd81359bb255cbf7f8277b5'; $src = "$out\showcase-src"
git init -q $src; Assert-Exit 'git init'
git -C $src fetch -q --depth 1 https://github.com/anokye-labs/kbexplorer-template.git $showcase; Assert-Exit 'fetch the public content'
git -C $src -c core.autocrlf=false checkout -q FETCH_HEAD; Assert-Exit 'check out the public content'
node "$tools\make-showcase.mjs" $src $payload; Assert-Exit 'showcase'
node "$tools\make-icons.mjs" "$payload\showcase.json" "$payload\showcase.config.json" "$payload\showcase.icons.json"; Assert-Exit 'icons'
dotnet publish "$app\Kbx10Spike.csproj" -c Release -o "$out\layout" -v q -nologo; Assert-Exit 'publish'
# winapp puts a new signing certificate in the user's store on every build. Remove the one this build added.
$mine = { Get-ChildItem Cert:\CurrentUser\My | Where-Object Subject -eq 'CN=KBX-10 Spike Test Only' | ForEach-Object Thumbprint }
$before = @(& $mine)
try { winapp package "$out\layout" --manifest "$app\Package.appxmanifest" --output "$out\kbx10-spike.msix" --generate-cert --publisher 'CN=KBX-10 Spike Test Only' -q; Assert-Exit 'package' }
finally { & $mine | Where-Object { $_ -notin $before } | ForEach-Object { Remove-Item "Cert:\CurrentUser\My\$_" -DeleteKey } }
[ordered]@{ commit = git -C $root rev-parse HEAD; uncommittedChanges = [bool](git -C $root status --porcelain -- .); node = & "$payload\node.exe" --version; showcase = $showcase; msixSha256 = (Get-FileHash "$out\kbx10-spike.msix").Hash } | ConvertTo-Json | Set-Content "$out\build.json"
Get-ChildItem $out -File | Select-Object Name, @{ n = 'MB'; e = { [math]::Round($_.Length / 1MB, 1) } }
