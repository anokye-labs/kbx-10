# Times each stage of following a relationship, in two app launches. It measures and has no limits of its own.
$set = 'fixture'; . "$PSScriptRoot\guest-lib.ps1"

try {
  Install
  $facts.columns = 'total, key to request, engine, list, map, layout, cleanup pause, full cleanups, items, wait for frame (ms, except full cleanups and items)'
  foreach ($launch in 1..2) {
    Remove-Item "$state\session.json" -ErrorAction SilentlyContinue # or the last place decides which topic is measured
    $before = Launch; $before = Wait-For { param($c) $c.focusedControl -eq 'Items' } 5; $good = 0
    foreach ($n in 1..100) {
      Press Enter; $a = Wait-For { param($c) $c.focusedControl -eq 'Explore' } 5
      Press Enter; $b = Wait-For { param($c) $c.center -eq $before.focusItem -and $c.focusedControl -eq 'Items' } 5
      Press Esc; $d = Wait-For { param($c) $c.center -eq $before.center -and $c.focusedControl -eq 'Items' } 5
      if ($a -and $b -and $d) { $good++ }
    }
    $c = Wait-For { param($c) $true } 5; $facts["explore$launch"] = $c.latency.explore; $facts["follows$launch"] = @($c.follows | ForEach-Object { $_ -join ', ' })
    Check "launch $launch completed 100 round trips" ($good -eq 100) "$good of 100"
    Stop-Process -Id $app.Id -Force; Start-Sleep -Milliseconds 800
  }
  Write-Report $true
} catch { Check 'the script finished' $false "$_ $($_.ScriptStackTrace)" }
finally { Finish }
