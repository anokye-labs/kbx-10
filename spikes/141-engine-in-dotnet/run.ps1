# Runs every check. Needs Windows x64, Node, the .NET 10 SDK, git and a network connection. Installs nothing outside this folder.
# -EngineCheckout is optional: a built checkout of kbexplorer-engine, to compare the published Engine with.
param([string]$EngineCheckout)
$ErrorActionPreference = 'Stop'
$work = "$PSScriptRoot\work"
function Assert-Exit([string]$Step) { if ($LASTEXITCODE -ne 0) { throw "$Step failed with exit code $LASTEXITCODE" } }
Remove-Item $work -Recurse -Force -ErrorAction Ignore; New-Item $work -ItemType Directory | Out-Null
Push-Location $PSScriptRoot
try {
    npm ci --ignore-scripts --no-audit --no-fund --loglevel=error; Assert-Exit 'npm ci'
    # KBX's own public content at a fixed commit.
    git init -q "$work\template"; Assert-Exit 'git init'
    git -C "$work\template" fetch -q --depth 1 https://github.com/anokye-labs/kbexplorer-template.git 318653688935b2701d6e24c7482c80abfb0d0536; Assert-Exit 'fetch the content'
    git -C "$work\template" -c core.autocrlf=false checkout -q FETCH_HEAD; Assert-Exit 'check out the content'
    node ..\141-native-runtime\engine-host\make-fixture.mjs "$work\fixture-source.json"; Assert-Exit 'fixture'
    npx esbuild entry.mjs --bundle --format=iife --platform=browser --target=es2022 --alias:path=./no-files.mjs --alias:fs/promises=./no-files.mjs --alias:node:path=./no-files.mjs --alias:node:fs/promises=./no-files.mjs "--outfile=$work\engine.js" --log-level=warning; Assert-Exit 'bundle'
    Copy-Item custom-provider.mjs $work
    dotnet build dotnet -c Release -o "$work\bin" -v q -nologo | Out-Null; Assert-Exit 'build'
    '== In Node'; node make-graphs.mjs "$work\template" "$work\fixture-source.json" $work; Assert-Exit 'graphs in Node'
    node restricted-text.mjs; Assert-Exit 'restricted text'
    if ($EngineCheckout) { node compare-engines.mjs $EngineCheckout $work; Assert-Exit 'compare engines' }
    '== In .NET'
    foreach ($check in 'same', 'wikipedia', 'neighbors-engine', 'neighbors-app', 'custom-provider', 'github', 'stuck', 'memory-limit') { & "$work\bin\EngineInDotnet.exe" $check $work; Assert-Exit $check }
    & "$work\bin\EngineInDotnet.exe" memory-crash $work 2>&1 | Out-Null; "V8's own memory limit: the whole process ended with exit code $LASTEXITCODE"
    $global:LASTEXITCODE = 0
} finally { Pop-Location }
