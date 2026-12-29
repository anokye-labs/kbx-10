# Runs inside Windows Sandbox (Windows PowerShell 5.1). Drives the installed app with real key events and UI Automation.
$ErrorActionPreference = 'Stop'
$in = 'C:\kbx\in'; $out = 'C:\kbx\out'
$checks = New-Object Collections.ArrayList; $facts = [ordered]@{}; $gates = New-Object Collections.ArrayList
function Write-Report([bool]$Finished) { [ordered]@{ finished = $Finished; facts = $facts; gates = $gates; checks = $checks } | ConvertTo-Json -Depth 8 | Set-Content "$out\results.json" -Encoding UTF8 }
function Check([string]$Name, [bool]$Pass, $Detail) { [void]$checks.Add([ordered]@{ name = $Name; pass = $Pass; detail = "$Detail" }); Write-Report $false }
# Performance never decides pass or fail here: a Sandbox on a workstation is not the reference device.
function Gate([string]$Name, $Limit, $Measured, [int]$Samples, [int]$Needed, [string]$Blocked) {
  $result = if ($Blocked) { "not measurable here: $Blocked" } elseif ($Samples -lt $Needed) { "too few samples, needs $Needed" } elseif ($Measured -le $Limit) { 'within limit here' } else { 'over limit here' }
  [void]$gates.Add([ordered]@{ gate = $Name; limitMs = $Limit; measuredMs = $Measured; samples = $Samples; result = $result }) }
# Before any window work, or screenshots are cropped on a scaled display.
Add-Type -Namespace N -Name D -MemberDefinition '[DllImport("user32")] public static extern bool SetProcessDPIAware();'; [void][N.D]::SetProcessDPIAware()
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes, System.Windows.Forms, System.Drawing
Add-Type -Namespace N -Name K -MemberDefinition '[DllImport("user32")] public static extern void keybd_event(byte k, byte s, uint f, UIntPtr x); [DllImport("user32")] public static extern bool SetForegroundWindow(IntPtr h);'
$vk = @{ Up = 0x26; Down = 0x28; Enter = 0x0D; Esc = 0x1B; F6 = 0x75; F9 = 0x78; F11 = 0x7A; F12 = 0x7B }
function Press([string]$Key) { [N.K]::keybd_event($vk[$Key], 0, 0, [UIntPtr]::Zero); [N.K]::keybd_event($vk[$Key], 0, 2, [UIntPtr]::Zero) }
function Shot([string]$Name) {
  $b = [Windows.Forms.Screen]::PrimaryScreen.Bounds; $bmp = New-Object Drawing.Bitmap $b.Width, $b.Height
  $g = [Drawing.Graphics]::FromImage($bmp); $g.CopyFromScreen(0, 0, 0, 0, $bmp.Size); $bmp.Save("$out\$Name.png"); $g.Dispose(); $bmp.Dispose()
}
function Context { for ($i = 0; $i -lt 20; $i++) { try { return Get-Content "$state\context.json" -Raw -Encoding UTF8 | ConvertFrom-Json } catch { Start-Sleep -Milliseconds 25 } } }
# Only context written after this call counts, so a stale file can never pass a check.
function Wait-For([scriptblock]$Until, [int]$Seconds = 30) {
  $from = [DateTimeOffset]::Now; $limit = $from.AddSeconds($Seconds)
  while ([DateTimeOffset]::Now -lt $limit) { $c = Context; if ($c -and [DateTimeOffset]::Parse($c.writtenAt) -gt $from -and (& $Until $c)) { return $c }; Start-Sleep -Milliseconds 50 }
  return $null
}
function Launch { $script:app = $null; Start-Process $alias -ArgumentList '--test'; $c = Wait-For { param($c) $c.state -eq 'ready' } 60
  $script:app = Get-Process Kbx10Spike -ErrorAction SilentlyContinue | Select-Object -First 1
  if ($app) { [void][N.K]::SetForegroundWindow($app.MainWindowHandle) }; return $c }
function Element([string]$Id) { $c = New-Object Windows.Automation.PropertyCondition ([Windows.Automation.AutomationElement]::AutomationIdProperty), $Id
  $p = New-Object Windows.Automation.PropertyCondition ([Windows.Automation.AutomationElement]::ProcessIdProperty), $app.Id
  $w = [Windows.Automation.AutomationElement]::RootElement.FindFirst('Children', $p); if ($w) { $w.FindFirst('Descendants', $c) } }

try {
  $facts.build = Get-Content "$in\build.json" -Raw | ConvertFrom-Json
  $os = Get-CimInstance Win32_OperatingSystem; $facts.os = "$($os.Caption) $($os.Version)"
  $facts.cpus = [Environment]::ProcessorCount; $facts.memoryGB = [math]::Round($os.TotalVisibleMemorySize / 1MB, 1)
  $facts.gpu = (Get-CimInstance Win32_VideoController | ForEach-Object Name) -join ', '
  $facts.screen = "$([Windows.Forms.Screen]::PrimaryScreen.Bounds)"
  $facts.systemNode = [bool](Get-Command node.exe -ErrorAction SilentlyContinue)
  $online = $false; try { $t = New-Object Net.Sockets.TcpClient; $online = $t.ConnectAsync('1.1.1.1', 443).Wait(3000) } catch {}
  Check 'the machine is offline' (-not $online) "tcp 1.1.1.1:443 reachable=$online"

  $sw = [Diagnostics.Stopwatch]::StartNew(); Add-AppxPackage "$in\kbx10-spike.msix"; $facts.installSeconds = [math]::Round($sw.Elapsed.TotalSeconds, 1)
  $pkg = Get-AppxPackage AnokyeLabs.Kbx10Spike; $state = "$env:LOCALAPPDATA\Packages\$($pkg.PackageFamilyName)\LocalState"; $alias = "$env:LOCALAPPDATA\Microsoft\WindowsApps\kbx10spike.exe"
  Check 'the signed package installs' ([bool]$pkg) "$($pkg.PackageFullName) signature=$($pkg.SignatureKind)"

  $starts = @(); $c = Launch
  if (-not $c) { Shot 'failed-start'; Check 'first launch becomes usable' $false "context=$(Get-Content "$state\context.json" -Raw -ErrorAction SilentlyContinue)"; throw 'The app never became ready' }
  $starts += $c.readyMs; $facts.view = "$($c.width)x$($c.height) scale $($c.scale)"; $facts.engine = $c.engine; $facts.engineLoadMs = $c.engineLoadMs
  Check 'first launch becomes usable' $true "$($c.readyMs) ms from process start"
  Check 'the published Engine loaded the approved fixture' ($c.nodes -eq 10000 -and $c.relationships -eq 50000 -and $c.engine -eq '0.2.2') "$($c.nodes) nodes, $($c.relationships) relationships, Engine $($c.engine)"
  Check 'the largest topic creates 500 map marks and says what was left out' ($c.marks -eq 500 -and $c.status -like '499 of 510 related items*') "$($c.marks) unlabelled marks, $($c.listItems) list items (scrolled), status '$($c.status)'"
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
  Press F9
  foreach ($n in 1..100) {
    Press Enter; [void](Wait-For { param($c) $c.focusedControl -eq 'Explore' } 5)
    Press Enter; [void](Wait-For { param($c) $c.center -eq $before.focusItem -and $c.focusedControl -eq 'Items' } 5)
    Press Esc; [void](Wait-For { param($c) $c.center -eq $before.center -and $c.focusedControl -eq 'Items' } 5)
  }
  $facts.rebuildMs = (Context).rebuildMs
  $facts.navigationFramesMs = (Wait-For { param($c) $true } 5).frames # a long frame here is time the app cannot react to a key
  $c = Wait-For { param($c) $c.latency.explore.count -ge 100 -and $c.center -eq $before.center } 10
  Check 'following and going back 100 times ends in the same place' ($c -and $c.focusItem -eq $before.focusItem) "$((Context).latency.explore.count) follows, at $((Context).center) / $((Context).focusItem)"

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
  Check 'an unreadable draft is kept and reported on screen' ($c -and $c.status -like '*could not be read*related items*' -and (Get-Content "$state\session.json.unreadable" -Raw) -like '{ broken*') "status '$($c.status)'"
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
finally {
  if ($state -and (Test-Path "$state\crash.txt")) { Copy-Item "$state\crash.txt" $out; Check 'the run left no crash report' $false 'see crash.txt' }
  Get-WinEvent -FilterHashtable @{ LogName = 'Application'; Level = 1, 2 } -ErrorAction SilentlyContinue | Where-Object Message -match 'Kbx10Spike' | Select-Object -First 5 | Format-List TimeCreated, ProviderName, Message | Out-File "$out\app-events.txt" -Encoding UTF8 -Width 400
  Set-Content "$out\done.txt" 'done' }
