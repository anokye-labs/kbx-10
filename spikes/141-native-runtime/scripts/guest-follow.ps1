# Measuring only. Times each stage of following a relationship, in two app launches.
$set = 'fixture'; . "$PSScriptRoot\guest-lib.ps1"
try {
  Install; $facts.rows = @()
  foreach ($launch in 1..2) {
    $c = Launch; $c = Wait-For { param($c) $c.focusedControl -eq 'Items' } 5; $before = $c; $good = 0
    foreach ($n in 1..100) {
      Press Enter; $a = Wait-For { param($c) $c.focusedControl -eq 'Explore' } 5
      Press Enter; $b = Wait-For { param($c) $c.center -eq $before.focusItem -and $c.focusedControl -eq 'Items' } 5
      Press Esc; $d = Wait-For { param($c) $c.center -eq $before.center -and $c.focusedControl -eq 'Items' } 5
      if ($a -and $b -and $d) { $good++ } }
    $c = Wait-For { param($c) $true } 5; $facts["launch$launch"] = @($c.follows | ForEach-Object { $_ -join ',' }); $facts["explore$launch"] = $c.latency.explore
    Check "launch $launch completed 100 round trips" ($good -eq 100) "$good"
    Stop-Process -Id $app.Id -Force; Start-Sleep -Milliseconds 800 }
  Write-Report $true
} catch { Check 'the script finished' $false "$_ $($_.ScriptStackTrace)" } finally { Finish }
