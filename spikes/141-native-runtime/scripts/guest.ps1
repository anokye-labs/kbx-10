# The main checks, on the generated 10,000 item set. Runs inside Windows Sandbox.
$set = 'fixture'; . "$PSScriptRoot\guest-lib.ps1"

try {
  Install

  $starts = @(); $c = Launch
  if (-not $c) { Shot 'failed-start'; Check 'first launch becomes usable' $false "context=$(Get-Content "$state\context.json" -Raw -ErrorAction SilentlyContinue)"; throw 'The app never became ready' }
  $starts += $c.readyMs; $facts.view = "$($c.width)x$($c.height) scale $($c.scale)"; $facts.engine = $c.engine; $facts.engineLoadMs = $c.engineLoadMs
  Check 'first launch becomes usable' $true "$($c.readyMs) ms from process start"
  Check 'the published Engine loaded the approved fixture' ($c.nodes -eq 10000 -and $c.relationships -eq 50000 -and $c.engine -eq '0.2.2') "$($c.nodes) nodes, $($c.relationships) relationships, Engine $($c.engine)"
  Check 'the largest topic creates 500 map marks and says what was left out' ($c.marks -eq 500 -and $c.status -like '499 of 510 related items*') "$($c.marks) marks, $($c.map.names) named, $($c.map.lines) lines, $($c.listItems) list items (scrolled), status '$($c.status)'"
  $c = Wait-For { param($c) $c.focusedControl -eq 'Items' } 5; Shot 'start'
  Check 'keyboard focus starts on an item' ([bool]$c) "$((Context).focusedControl)"
  $heading = Element 'Heading'; $focus = [Windows.Automation.AutomationElement]::FocusedElement.Current
  Check 'UI Automation reads the heading and the focused item' ($heading -and $heading.Current.Name -and $focus.Name -and $focus.ControlType.ProgrammaticName -eq 'ControlType.ListItem') "heading='$($heading.Current.Name)' focus='$($focus.Name)' $($focus.ControlType.ProgrammaticName)"
  $missing = 'Heading', 'Status', 'Items', 'Idea', 'IdeaStatus' | Where-Object { -not (Element $_) }
  Check 'main controls have automation ids' (-not $missing) "missing: $($missing -join ', ')"

  # Hold the context file open often: replacing it while it was open used to crash the app.
  $reader = Start-Job { param($f) $n = 0; $end = [DateTime]::Now.AddSeconds(5); while ([DateTime]::Now -lt $end) { try { $h = [IO.File]::Open($f, 'Open', 'Read', 'ReadWrite'); Start-Sleep -Milliseconds 15; $h.Dispose(); $n++ } catch {}; Start-Sleep -Milliseconds 5 }; $n } -ArgumentList "$state\context.json"
  $opens = [int](Receive-Job $reader -Wait -AutoRemoveJob)
  $c = Wait-For { param($c) $c.state -eq 'ready' } 5; Check 'the app survives its context file being read' ($c -and -not $app.HasExited -and $opens -ge 50) "held open $opens times"
  Press F9
  $first = (Context).focusItem; for ($i = 0; $i -lt 110; $i++) { Press Down; Start-Sleep -Milliseconds 60 }
  $c = Wait-For { param($c) $c.latency.focus.count -ge 100 } 10
  Check 'Down moves focus through the list' ($c -and $c.focusItem -ne $first) "$($c.latency.focus.count) moves measured"
  for ($i = 0; $i -lt 105; $i++) { Press Enter; Start-Sleep -Milliseconds 90; Press Esc; Start-Sleep -Milliseconds 70 }
  $c = Wait-For { param($c) $c.latency.close.count -ge 100 -and $c.view -eq 'items' } 10
  Check 'Enter opens and Escape closes detail' ([bool]$c) "open=$((Context).latency.open.count) close=$((Context).latency.close.count)"

  $facts.uiThreadFramesMs = (Wait-For { param($c) $true } 5).frames # keyboard segment only

  $before = Wait-For { param($c) $true } 5; Press Enter; $c = Wait-For { param($c) $c.view -eq 'detail' } 5; Shot 'detail'
  Check 'detail moves focus to its action' ($c.focusedControl -eq 'Explore') $c.focusedControl
  Press Enter; $there = Wait-For { param($c) $c.center -eq $before.focusItem } 5
  Check 'a relationship can be followed' ([bool]$there) "$($before.center) to $($there.center)"
  Press Esc; $back = Wait-For { param($c) $c.center -eq $before.center } 5
  Check 'Escape returns to the same place' ($back -and $back.focusItem -eq $before.focusItem) "$($back.center) / $($back.focusItem), expected $($before.focusItem)"
  # Waits for each step. With fixed pauses, keys queued up while the 500-item view was rebuilt and 16 of 100 follows were lost.
  Press F9; $follows = (Context).latency.explore.count; $good = 0
  foreach ($n in 1..100) {
    Press Enter; $a = Wait-For { param($c) $c.focusedControl -eq 'Explore' } 5
    Press Enter; $b = Wait-For { param($c) $c.center -eq $before.focusItem -and $c.focusedControl -eq 'Items' } 5
    Press Esc; $d = Wait-For { param($c) $c.center -eq $before.center -and $c.focusedControl -eq 'Items' } 5
    if ($a -and $b -and $d) { $good++ }
  }
  $facts.rebuildMs = (Context).rebuildMs; $facts.map = (Context).map
  $facts.navigationFramesMs = (Wait-For { param($c) $true } 5).frames # a long frame here is time the app cannot react to a key
  $c = Wait-For { param($c) $c.latency.explore.count -ge $follows + 100 -and $c.center -eq $before.center } 10
  Check 'following and going back 100 times ends in the same place' ($c -and $good -eq 100 -and $c.focusItem -eq $before.focusItem) "$good of 100 round trips completed, at $((Context).center) / $((Context).focusItem)"

  Press F6; Start-Sleep -Milliseconds 300
  foreach ($n in 1..105) { [Windows.Forms.SendKeys]::SendWait("idea $n"); Press Enter; Start-Sleep -Milliseconds 60 }
  $c = Wait-For { param($c) $c.ideas -eq 105 } 10; Shot 'ideas'
  Check 'ideas can be added by keyboard' ([bool]$c) "$((Context).ideas) of 105"
  $facts.latencyMs = (Context).latency # from the key reaching the app to the next XAML frame; excludes time queued before that and the display
  Press F6; $here = Wait-For { param($c) $c.focusedControl -eq 'Items' } 5

  $web = @(Get-Process -Id $app.Id -Module | Where-Object ModuleName -match 'webview|msedge|chrome|electron' | ForEach-Object ModuleName)
  Check 'no browser component is loaded' (-not $web -and -not (Get-Process msedgewebview2 -ErrorAction SilentlyContinue)) "modules: $($web -join ', ')"

  $old = $here.enginePid; $sw.Restart(); Press F11
  [void](Wait-For { param($c) $c.state -eq 'recovering' } 5); foreach ($n in 1..6) { Press Enter; Start-Sleep -Milliseconds 150 } # must not disturb the reopen
  $c = Wait-For { param($c) $c.recoveries -eq 1 -and $c.state -eq 'ready' -and $c.enginePid -ne $old } 30; $facts.engineCrashRecoveryMs = $sw.ElapsedMilliseconds
  Check 'an Engine crash recovers in place while Enter is pressed' ($c.view -eq 'items' -and $c -and $c.center -eq $here.center -and $c.focusItem -eq $here.focusItem) "$($sw.ElapsedMilliseconds) ms; $($c.center) / $($c.focusItem)"
  $old = $c.enginePid; $sw.Restart(); Press F12; Start-Sleep -Milliseconds 500; $facts.aliveAfterHangKey = [bool](Get-Process -Id $app.Id -ErrorAction SilentlyContinue)
  $c = Wait-For { param($c) $c.recoveries -eq 2 -and $c.state -eq 'ready' -and $c.enginePid -ne $old } 40; $facts.engineHangRecoveryMs = $sw.ElapsedMilliseconds
  Check 'a stuck Engine is replaced' ($c -and -not (Get-Process -Id $old -ErrorAction SilentlyContinue)) "$($sw.ElapsedMilliseconds) ms including the 5 s limit"

  $old = $c.enginePid; Press F6; Start-Sleep -Milliseconds 300; [Windows.Forms.SendKeys]::SendWait('half a'); Press F11
  $c = Wait-For { param($c) $c.recoveries -eq 3 -and $c.state -eq 'ready' -and $c.enginePid -ne $old } 30; [Windows.Forms.SendKeys]::SendWait('n idea')
  $c = Wait-For { param($c) $c.typed -eq 'half an idea' } 5
  Check 'recovery does not interrupt typing' ($c -and $c.focusedControl -eq 'Idea') "typed '$((Context).typed)', focus $((Context).focusedControl)"
  $typedAt = [DateTimeOffset]::Now; [void](Wait-For { param($c) [DateTimeOffset]::Parse($c.savedAt) -gt $typedAt } 10)

  $enginePid = $c.enginePid; Stop-Process -Id $app.Id -Force; Start-Sleep -Seconds 1
  Check 'a killed app leaves no Engine process' (-not (Get-Process -Id $enginePid -ErrorAction SilentlyContinue)) "pid $enginePid"
  $sw.Restart(); $r = Launch; $facts.relaunchMs = $sw.ElapsedMilliseconds; $starts += $r.readyMs
  $saved = Get-Content "$state\session.json" -Raw -Encoding UTF8 | ConvertFrom-Json; $same = ($saved.Ideas -join '|') -ceq ((1..105 | ForEach-Object { "idea $_" }) -join '|')
  Check 'relaunch restores every idea, the unfinished one and the place' ($same -and $r.ideas -eq 105 -and $r.typed -eq 'half an idea' -and $r.center -eq $here.center -and $r.focusItem -eq $here.focusItem) "$($r.ideas) ideas, text identical=$same, typed '$($r.typed)', $($r.center) / $($r.focusItem), $($sw.ElapsedMilliseconds) ms"
  foreach ($n in 1..4) { Stop-Process -Id $app.Id -Force; Start-Sleep -Milliseconds 700; $l = Launch; if (-not $l) { throw "Relaunch $n never became ready" }; $starts += $l.readyMs }
  $facts.startsMs = $starts # one first launch, then warm relaunches
  Stop-Process -Id $app.Id -Force; Start-Sleep -Milliseconds 700; Set-Content "$state\session.json" '{ broken'; $c = Launch
  function Kept { Get-ChildItem "$state\session.json.unreadable-*" | Sort-Object Name | Select-Object -Last 1 | Get-Content -Raw }
  Check 'an unreadable draft is kept and reported on screen' ($c -and $c.status -like '*could not be read*related items*' -and (Kept) -like '{ broken*') "status '$($c.status)'"
  foreach ($bad in '{"Ideas":null}', '{"Trail":["broken"]}', 'null') {
    Stop-Process -Id $app.Id -Force; Start-Sleep -Milliseconds 700; Set-Content "$state\session.json" $bad -NoNewline; $c = Launch
    Check "valid JSON that is not a draft is kept too: $bad" ($c -and $c.status -like '*could not be read*' -and (Kept) -eq $bad) "status '$($c.status)'"
  }
  $copies = @(Get-ChildItem "$state\session.json.unreadable-*").Count; Check 'a later bad draft does not replace an earlier one' ($copies -eq 4) "$copies copies"

  # Something else holds the draft, so it can be neither read nor copied.
  Stop-Process -Id $app.Id -Force; Start-Sleep -Milliseconds 700; Set-Content "$state\session.json" '{"Ideas":["precious"],"Trail":[]}' -NoNewline
  $hold = [IO.File]::Open("$state\session.json", 'Open', 'ReadWrite', 'None'); try { $c = Launch } finally { $hold.Close() }
  Start-Sleep -Seconds 5; $said = (Element 'IdeaStatus').Current.Name
  Check 'a draft that cannot be read or copied is never saved over' ($c -and $c.status -like '*It is untouched*' -and $said -eq 'Draft not saved' -and (Get-Content "$state\session.json" -Raw) -eq '{"Ideas":["precious"],"Trail":[]}') "status '$($c.status)', ideas '$said'"
  Press F6; Start-Sleep -Milliseconds 300; [Windows.Forms.SendKeys]::SendWait('keep me'); Press Enter; $c = Wait-For { param($c) $c.typed -eq 'keep me' } 5
  Check 'an idea that cannot be saved stays in the box' ($c -and $c.ideas -eq 0) "typed '$((Context).typed)', $((Context).ideas) ideas"
  $crash = Test-Path "$state\crash.txt"; if ($crash) { Copy-Item "$state\crash.txt" $out }
  Check 'the app never crashed' (-not $crash) '' # before uninstall deletes the evidence

  $l = $facts.latencyMs; foreach ($k in 'focus', 'open', 'close', 'explore', 'idea') { Gate "input p95: $k" 100 $l.$k.p95 $l.$k.count 100 }
  $b = [Windows.Forms.Screen]::PrimaryScreen.Bounds; $why = if ($facts.gpu -match 'Remote Display') { 'remote display adapter' } elseif ($b.Width -ne 1920 -or $b.Height -ne 1080) { "$($b.Width)x$($b.Height), not 1920x1080" }
  Gate 'frame p95' 16.7 $facts.uiThreadFramesMs.p95 $facts.uiThreadFramesMs.count 1 $why; Gate 'frame p99' 33.3 $facts.uiThreadFramesMs.p99 $facts.uiThreadFramesMs.count 1 $why
  Gate 'cold start' 8000 $starts[0] 1 20; Gate 'crash relaunch' 10000 $facts.relaunchMs 1 1
  Stop-Process -Id $app.Id -Force; Start-Sleep -Milliseconds 500; Remove-AppxPackage $pkg.PackageFullName
  Check 'uninstall removes the app' (-not (Get-AppxPackage AnokyeLabs.Kbx10Spike)) ''
  Write-Report $true
} catch { Check 'the run finished' $false "$($_.Exception.Message) at line $($_.InvocationInfo.ScriptLineNumber)"; Shot 'error' }
finally { Finish }
