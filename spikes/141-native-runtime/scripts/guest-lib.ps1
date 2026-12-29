# Shared by the scripts that run inside Windows Sandbox (Windows PowerShell 5.1). They drive the installed app with real key events and UI Automation.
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
$vk = @{ Up = 0x26; Down = 0x28; Left = 0x25; Right = 0x27; Enter = 0x0D; Esc = 0x1B; F6 = 0x75; F9 = 0x78; F11 = 0x7A; F12 = 0x7B }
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
function Launch { $script:app = $null; Start-Process $alias -ArgumentList '--test', '--set', $set; $c = Wait-For { param($c) $c.state -eq 'ready' } 60
  $script:app = Get-Process Kbx10Spike -ErrorAction SilentlyContinue | Select-Object -First 1
  if ($app) { [void][N.K]::SetForegroundWindow($app.MainWindowHandle) }; return $c }
function Element([string]$Id) { $c = New-Object Windows.Automation.PropertyCondition ([Windows.Automation.AutomationElement]::AutomationIdProperty), $Id
  $p = New-Object Windows.Automation.PropertyCondition ([Windows.Automation.AutomationElement]::ProcessIdProperty), $app.Id
  $w = [Windows.Automation.AutomationElement]::RootElement.FindFirst('Children', $p); if ($w) { $w.FindFirst('Descendants', $c) } }

function Install {
  $facts.build = Get-Content "$in\build.json" -Raw | ConvertFrom-Json
  $os = Get-CimInstance Win32_OperatingSystem; $facts.os = "$($os.Caption) $($os.Version)"
  $facts.cpus = [Environment]::ProcessorCount; $facts.memoryGB = [math]::Round($os.TotalVisibleMemorySize / 1MB, 1)
  $facts.gpu = (Get-CimInstance Win32_VideoController | ForEach-Object Name) -join ', '
  $facts.screen = "$([Windows.Forms.Screen]::PrimaryScreen.Bounds)"
  $facts.systemNode = [bool](Get-Command node.exe -ErrorAction SilentlyContinue)
  $online = $false; try { $t = New-Object Net.Sockets.TcpClient; $online = $t.ConnectAsync('1.1.1.1', 443).Wait(3000) } catch {}
  Check 'the machine is offline' (-not $online) "tcp 1.1.1.1:443 reachable=$online"

  $script:sw = [Diagnostics.Stopwatch]::StartNew(); Add-AppxPackage "$in\kbx10-spike.msix"; $facts.installSeconds = [math]::Round($sw.Elapsed.TotalSeconds, 1)
  $script:pkg = Get-AppxPackage AnokyeLabs.Kbx10Spike; $script:state = "$env:LOCALAPPDATA\Packages\$($pkg.PackageFamilyName)\LocalState"; $script:alias = "$env:LOCALAPPDATA\Microsoft\WindowsApps\kbx10spike.exe"
  Check 'the signed package installs' ([bool]$pkg) "$($pkg.PackageFullName) signature=$($pkg.SignatureKind)"
}
function Finish {
  if ($state -and (Test-Path "$state\crash.txt")) { Copy-Item "$state\crash.txt" $out; Check 'the run left no crash report' $false 'see crash.txt' }
  Get-WinEvent -FilterHashtable @{ LogName = 'Application'; Level = 1, 2 } -ErrorAction SilentlyContinue | Where-Object Message -match 'Kbx10Spike' | Select-Object -First 5 | Format-List TimeCreated, ProviderName, Message | Out-File "$out\app-events.txt" -Encoding UTF8 -Width 400
  Set-Content "$out\done.txt" 'done' }
