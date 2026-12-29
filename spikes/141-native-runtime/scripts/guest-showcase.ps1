# Checks the native map and reading view on kbexplorer's own public content. Runs inside Windows Sandbox.
$set = 'showcase'; . "$PSScriptRoot\guest-lib.ps1"
# Reads the state again after every press. Reading an older state once stopped one item too far.
function Go-To([string]$Id) { for ($i = 0; $i -lt 80; $i++) { $c = Wait-For { param($c) $true } 5; if ($c.focusItem -eq $Id) { return $true }; $was = $c.focusItem; Press Down; if (-not (Wait-For { param($c) $c.focusItem -ne $was } 2)) { return $false } }; return $false }

try {
  Install
  $c = Launch; if (-not $c) { Shot 'failed-start'; throw "The app never became ready: $(Get-Content "$state\context.json" -Raw -ErrorAction SilentlyContinue)" }
  $facts.view = "$($c.width)x$($c.height) scale $($c.scale)"; $facts.engine = $c.engine; $facts.engineLoadMs = $c.engineLoadMs; $facts.readyMs = $c.readyMs
  Check 'the public content loads through the published Engine' ($c.set -eq 'showcase' -and $c.nodes -eq 578 -and $c.relationships -eq 1226) "$($c.nodes) items, $($c.relationships) relationships, Engine $($c.engine)"
  $c = Wait-For { param($c) $c.focusedControl -eq 'Items' -and $c.map.lines -gt 0 } 10; Start-Sleep -Milliseconds 500; Shot 'map-start'
  Check 'the first map has names, icons and typed lines' ($c -and $c.map.names -ge 10 -and $c.map.icons -ge 10 -and $c.map.lineStyles -ge 2) "$($c.marks) marks, $($c.map.names) names, $($c.map.icons) icons, $($c.map.lines) lines in $($c.map.lineStyles) styles"

  $found = Go-To 'readme'; Press F9; Press Enter; $c = Wait-For { param($c) $c.focusedControl -eq 'Explore' -and $c.pageComplete } 5; Shot 'reading-readme'
  Check 'a long page is filled in completely' ($c -and $c.blocks -gt 60 -and $c.blocksShown -eq $c.blocks) "$($c.blocksShown) of $($c.blocks) parts on the page"
  Check 'an open item counts all its connections' ($c -and $c.relatedToOpen -eq 49 -and $c.relatedShown -eq 12 -and $c.status -like '*12 of 49 related items*') "$($c.relatedToOpen) connections, status '$($c.status)'"
  $facts.firstLongPageMs = $c.latency.open.max; $facts.longPageFramesMs = $c.frames
  Press Enter; $c = Wait-For { param($c) $c.center -eq 'readme' -and $c.focusedControl -eq 'Items' } 5; Start-Sleep -Milliseconds 500; Shot 'map-readme'
  Check 'a larger topic draws 40 items in full and the rest as dots' ($found -and $c -and $c.marks -gt 40 -and $c.map.icons -ge 30 -and $c.map.names -ge 15) "$($c.marks) marks, $($c.map.names) names, $($c.map.icons) icons, $($c.map.lines) lines in $($c.map.lineStyles) styles"

  $found = Go-To 'graph-network'; Start-Sleep -Milliseconds 300; Shot 'map-chosen'
  Press Enter; $c = Wait-For { param($c) $c.view -eq 'detail' -and $c.reading[-1] -eq 'graph-network' } 5; Start-Sleep -Milliseconds 500; Shot 'reading'
  Check 'formatted reading opens' ($found -and $c -and $c.blocks -ge 8 -and $c.textLinks -ge 2) "$($c.blocks) blocks, $($c.textLinks) links in the text, $($c.relatedShown) related items"
  $text = New-Object Windows.Automation.PropertyCondition ([Windows.Automation.AutomationElement]::NameProperty), 'Creating a Network'
  $links = New-Object Windows.Automation.PropertyCondition ([Windows.Automation.AutomationElement]::ControlTypeProperty), ([Windows.Automation.ControlType]::Hyperlink)
  $page = Element 'DetailText'; $heading = $page.FindFirst('Descendants', $text); $inText = @($page.FindAll('Descendants', $links))
  Check 'UI Automation sees headings and links in the text' ($heading -and $inText.Count -ge 2) "heading=$([bool]$heading), links: $(($inText | ForEach-Object { $_.Current.Name }) -join ', ')"
  Press Down; Press Down; $c = Wait-For { param($c) $c.scrolled -ge 399 } 5; Check 'two quick presses of Down scroll two steps' ([bool]$c) "offset $((Context).scrolled) of $((Context).scrollable)"

  # Lose the Engine while someone is reading. The page, the place on it and the item must stay.
  $was = Context; $old = $was.enginePid; Press F11
  $c = Wait-For { param($c) $c.recoveries -eq 1 -and $c.state -eq 'ready' -and $c.enginePid -ne $old } 30
  Check 'an Engine crash does not disturb reading' ($c -and $c.view -eq 'detail' -and $c.reading[-1] -eq 'graph-network' -and $c.scrolled -eq $was.scrolled -and $c.focusedControl -eq 'Explore' -and $c.status -like '*related items below*') "$($c.view), $($c.reading -join ' > '), offset $($c.scrolled), focus $($c.focusedControl), status '$($c.status)'"

  Press Right; Start-Sleep -Milliseconds 300; Shot 'reading-related'; Press Enter; $c = Wait-For { param($c) @($c.reading).Count -eq 2 } 5; $next = $c.reading[-1]
  Check 'the first related item is the first link in the text, and opens' ($next -eq 'graph-engine') "$($c.reading -join ' > ')"
  Press Esc; $c = Wait-For { param($c) @($c.reading).Count -eq 1 -and $c.scrolled -ge 399 } 5
  Check 'Escape goes back to the item before, at the same place in its text' ($c -and $c.reading[-1] -eq 'graph-network' -and [math]::Abs($c.scrolled - $was.scrolled) -le 1) "$((Context).reading -join ' > '), offset $((Context).scrolled), was $($was.scrolled)"
  $inText = @((Element 'DetailText').FindAll('Descendants', $links)); if ($inText) { $inText[0].GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke() }
  $c = Wait-For { param($c) @($c.reading).Count -eq 2 } 5; Check 'a link inside the text opens its item' ($c -and $c.reading[-1] -eq 'graph-engine') "$($c.reading -join ' > ')"
  Press Esc; Press Esc; $c = Wait-For { param($c) $c.view -eq 'items' -and $c.focusedControl -eq 'Items' } 5
  Check 'Escape returns to the map at the same item' ($c -and $c.center -eq 'readme' -and $c.focusItem -eq 'graph-network') "$($c.center) / $($c.focusItem)"

  $opens = (Wait-For { param($c) $true } 5).latency.open.count; $stayed = 0; foreach ($n in 1..10) { Press Enter; Press Esc; Start-Sleep -Milliseconds 400; $c = Wait-For { param($c) $true } 5; if ($c.view -eq 'items' -and $c.center -eq 'readme' -and $c.focusItem -eq 'graph-network') { $stayed++ } }
  Check 'Escape right after Enter cancels the open and stays on the topic' ($stayed -eq 10 -and $c.latency.open.count -eq $opens) "$stayed of 10, $($c.latency.open.count - $opens) opened anyway, at $($c.center) / $($c.focusItem), view $($c.view)"
  $kept = 0; foreach ($n in 1..10) {
    Press Enter; Press F6; Start-Sleep -Milliseconds 400; $c = Wait-For { param($c) $true } 5; if ($c.focusedControl -eq 'Idea' -and $c.view -eq 'items') { $kept++ }
    Press F6; [void](Wait-For { param($c) $c.view -eq 'items' -and $c.focusedControl -eq 'Items' } 5) }
  Check 'an item that is still opening does not take focus from typing' ($kept -eq 10 -and (Context).latency.open.count -eq $opens) "$kept of 10, $((Context).latency.open.count - $opens) opened anyway"
  $kept = 0; foreach ($n in 1..10) {
    Press Enter; Press F6; Press F6; Start-Sleep -Milliseconds 400; $c = Wait-For { param($c) $true } 5; if ($c.focusedControl -eq 'Items' -and $c.view -eq 'items') { $kept++ } }
  Check 'going to the idea box and back cancels an item that is still opening' ($kept -eq 10 -and (Context).latency.open.count -eq $opens) "$kept of 10, $((Context).latency.open.count - $opens) opened anyway"

  # Real text is far more varied than the fixture, so open everything this topic reaches.
  Press F9; $opened = 0; $empty = 0; for ($i = 0; $i -lt 60; $i++) { Press Up; Start-Sleep -Milliseconds 30 }
  $seen = @{}; for ($i = 0; $i -lt 60; $i++) {
    $c = Wait-For { param($c) $c.view -eq 'items' -and $c.focusedControl -eq 'Items' } 5; if (-not $c -or $seen[$c.focusItem]) { break }; $at = $c.focusItem; $seen[$at] = $true
    Press Enter; $r = Wait-For { param($c) $c.view -eq 'detail' -and $c.reading[-1] -eq $at -and $c.focusedControl -eq 'Explore' } 5; if ($r) { $opened++ }; Press Esc; [void](Wait-For { param($c) $c.view -eq 'items' } 5); Press Down; Start-Sleep -Milliseconds 60 }
  $c = Wait-For { param($c) $true } 5; $facts.latencyMs = $c.latency; $facts.framesMs = $c.frames; $facts.rebuildMs = $c.rebuildMs
  Check 'every item on the topic opens' ($c.center -eq 'readme' -and $seen.Count -eq 49 -and $opened -eq 49) "$opened of $($c.listItems)"
  $web = @(Get-Process -Id $app.Id -Module | Where-Object ModuleName -match 'webview|msedge|chrome|electron' | ForEach-Object ModuleName)
  Check 'no browser component is loaded' (-not $web -and -not (Get-Process msedgewebview2 -ErrorAction SilentlyContinue)) "modules: $($web -join ', ')"
  Check 'the app never crashed' (-not (Test-Path "$state\crash.txt") -and -not $app.HasExited) ''
  Write-Report $true
} catch { Check 'the run finished' $false "$($_.Exception.Message) at line $($_.InvocationInfo.ScriptLineNumber)"; Shot 'error' }
finally { Finish }
