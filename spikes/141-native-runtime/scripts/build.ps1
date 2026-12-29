# Builds the app with Node, the bridge, the published Engine and the fixture in one signed test package.
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot; $app = "$root\app"; $payload = "$app\payload"; $out = "$root\artifacts"
function Assert-Exit([string]$Step) { if ($LASTEXITCODE -ne 0) { throw "$Step failed with exit code $LASTEXITCODE" } }
Remove-Item $payload, $out -Recurse -Force -ErrorAction Ignore
New-Item $payload, $out -ItemType Directory -Force | Out-Null
Copy-Item "$root\engine-host\host.mjs", "$root\engine-host\package.json", "$root\engine-host\package-lock.json" $payload
Copy-Item (Get-Command node.exe).Source "$payload\node.exe"
npm ci --prefix $payload --omit=dev --ignore-scripts --no-audit --no-fund --loglevel=error; Assert-Exit 'npm ci'
node "$root\engine-host\make-fixture.mjs" "$payload\fixture.json"; Assert-Exit 'fixture'
dotnet publish "$app\Kbx10Spike.csproj" -c Release -o "$out\layout" -v q -nologo; Assert-Exit 'publish'
# winapp puts a new signing certificate in the user's store on every build. Remove the one this build added.
$mine = { Get-ChildItem Cert:\CurrentUser\My | Where-Object Subject -eq 'CN=KBX-10 Spike Test Only' | ForEach-Object Thumbprint }
$before = @(& $mine)
try { winapp package "$out\layout" --manifest "$app\Package.appxmanifest" --output "$out\kbx10-spike.msix" --generate-cert --publisher 'CN=KBX-10 Spike Test Only' -q; Assert-Exit 'package' }
finally { & $mine | Where-Object { $_ -notin $before } | ForEach-Object { Remove-Item "Cert:\CurrentUser\My\$_" -DeleteKey } }
[ordered]@{ commit = git -C $root rev-parse HEAD; uncommittedChanges = [bool](git -C $root status --porcelain -- .); node = & "$payload\node.exe" --version; msixSha256 = (Get-FileHash "$out\kbx10-spike.msix").Hash } | ConvertTo-Json | Set-Content "$out\build.json"
Get-ChildItem $out -File | Select-Object Name, @{ n = 'MB'; e = { [math]::Round($_.Length / 1MB, 1) } }
