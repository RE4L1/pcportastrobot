# CPU benchmark on the installed game: boots straight into Sky Garden (-lvl underwater_aerial_garden) with the
# exact environment the launcher's Play gives the game (AstroHybrid.exe --env), plus per-case overrides, and
# measures the frame times the renderer logs (KYTY_FRAME_TIMES_LOG) and the process's CPU use.
# Usage: Tests\cpu_bench.ps1 -Install D:\AstroBotPC -Cases base,tuned,base,tuned [-Seconds 150]
# Cases: 'base' = the launcher's settings as they are; any other name must be defined in $Extra below (its
# variables are added on top). Alternating cases controls for heat and background noise. The launcher's
# experimental CPU profile that 'tuned' used to measure was removed after these runs showed no gain.
param(
    [Parameter(Mandatory)][string]$Install,
    [string]$Cases = 'base,tuned',
    [int]$Seconds = 120,
    [int]$Warmup = 45,
    [string]$Exe = ''
)
$ErrorActionPreference = 'Stop'
$Extra = @{
    'w3'      = @{ KYTY_DRAW_PREP_WORKERS = '3' }
    'w4'      = @{ KYTY_DRAW_PREP_WORKERS = '4' }
    'nosteal' = @{ KYTY_DRAW_PREP_STEAL = '0' }
    'reserveoff' = @{ KYTY_CPU_RESERVE = 'off' }
    'coarse'  = @{ APS5_COARSE_TIMED_WAITS = '1' }
    'hot'     = @{ KYTY_HOT_PAGE_MAX = '8192'; KYTY_HOT_PAGE_FRAMES = '2'; KYTY_HOT_PAGE_QUIET_FRAMES = '30' }
    'hotahead' = @{ KYTY_HOT_PAGE_MAX = '8192'; KYTY_HOT_PAGE_FRAMES = '2'; KYTY_HOT_PAGE_QUIET_FRAMES = '30'; KYTY_FAULT_AHEAD_ADAPT = '2048' }
}
# The launcher keeps its settings in memory and saves them back: running both mixes their settings.
if (Get-Process AstroHybrid -ErrorAction SilentlyContinue) { throw 'Close the AstroHybrid launcher first: it would overwrite the settings this script changes and restores' }
$settingsPath = Join-Path $Install 'Build\astrohybrid-settings.json'
$originalSettings = [IO.File]::ReadAllText($settingsPath)
# A copy that survives the script being killed (the finally block below then never runs).
$backup = "$settingsPath.bench-backup"
if (-not (Test-Path $backup)) { [IO.File]::WriteAllText($backup, $originalSettings) } else { $originalSettings = [IO.File]::ReadAllText($backup) }
$stamp = Get-Date -Format yyyyMMdd-HHmmss
$out = Join-Path $Install "Logs\cpubench-$stamp"
New-Item -ItemType Directory -Force $out | Out-Null
$results = @()
try {
    foreach ($case in $Cases.Split(',')) {
        while (Get-Process AstroBot* -ErrorAction SilentlyContinue) { Start-Sleep 1 }
        # Settings for the measurement: windowed 720p, no FPS cap, no VSync, no upscaler or frame generation,
        # so the CPU is what limits the frame rate.
        $s = $originalSettings | ConvertFrom-Json
        $s.fullscreen = $false; $s.size = 0; $s.fps = 6; $s.vsync = $false; $s.upscale = 0; $s.upscaleAuto = $false
        $s.fgmode = 0; $s.fgAuto = $false; $s.fsrfg = $false; $s.overlay = 0; $s.lowlatency = $false
        [IO.File]::WriteAllText($settingsPath, ($s | ConvertTo-Json -Depth 8))

        $envLines = & (Join-Path $Install 'AstroHybrid.exe') --env | Out-String
        $env = @{}
        foreach ($line in $envLines -split "`r?`n") { if ($line -match '^([A-Z0-9_]+)=(.*)$') { $env[$Matches[1]] = $Matches[2] } }
        if ($Extra.ContainsKey($case)) { foreach ($k in $Extra[$case].Keys) { $env[$k] = $Extra[$case][$k] } }
        if ($Exe) { $env['ASTROHYBRID_EXE'] = $Exe }
        $csv = Join-Path $out "ft-$case-$([guid]::NewGuid().ToString('N').Substring(0,6)).csv"
        $env['KYTY_FRAME_TIMES_LOG'] = $csv
        $env.GetEnumerator() | Sort-Object Name | % { "$($_.Name)=$($_.Value)" } | Set-Content (Join-Path $out "env-$case.txt")

        $psi = New-Object Diagnostics.ProcessStartInfo 'cmd.exe', ('/c "' + (Join-Path $Install 'Run-AstroHybrid.bat') + '" -lvl underwater_aerial_garden')
        $psi.UseShellExecute = $false; $psi.CreateNoWindow = $true; $psi.WorkingDirectory = $Install
        foreach ($k in $env.Keys) { $psi.EnvironmentVariables[$k] = $env[$k] }
        $cmd = [Diagnostics.Process]::Start($psi)
        $t0 = Get-Date
        $game = $null
        while (-not $game -and ((Get-Date) - $t0).TotalSeconds -lt 30) { Start-Sleep -Milliseconds 300; $game = Get-Process AstroBot* -ErrorAction SilentlyContinue | Select -First 1 }
        if (-not $game) { throw "case $case : the game did not start" }
        Start-Sleep -Seconds $Warmup
        $game.Refresh(); $cpu0 = $game.TotalProcessorTime.TotalSeconds; $w0 = Get-Date
        $sysCpu = Get-Counter '\Processor(_Total)\% Processor Time' -SampleInterval 2 -MaxSamples ([int](($Seconds - $Warmup) / 2)) -ErrorAction SilentlyContinue
        $game.Refresh(); $cpu1 = $game.TotalProcessorTime.TotalSeconds; $wall = ((Get-Date) - $w0).TotalSeconds
        $alive = -not $game.HasExited
        Stop-Process -Id $game.Id -Force -ErrorAction SilentlyContinue
        $cmd.WaitForExit(10000) | Out-Null
        # Keep this run's game logs (the next run overwrites them): the tail only, they can be GBs.
        $tag = [IO.Path]::GetFileNameWithoutExtension($csv)
        foreach ($name in 'hybrid-run.out.log', 'hybrid-run.err.log') {
            $log = Join-Path $Install "Logs\$name"
            if (Test-Path $log) { Get-Content $log -Tail 300 | Set-Content (Join-Path $out "$tag-$name") }
        }

        # Frame times: the last ($Seconds - $Warmup) seconds of the CSV, microseconds (last numeric column).
        $ft = @()
        if (Test-Path $csv) {
            foreach ($line in [IO.File]::ReadLines($csv)) {
                $cols = $line.Split(',')
                $v = 0.0
                if ([double]::TryParse($cols[-1], [Globalization.NumberStyles]::Float, [Globalization.CultureInfo]::InvariantCulture, [ref]$v) -and $v -gt 0) { $ft += $v }
            }
        }
        $window = ($Seconds - $Warmup) * 1e6
        $tail = New-Object Collections.Generic.List[double]; $sum = 0
        for ($i = $ft.Count - 1; $i -ge 0 -and $sum -lt $window; $i--) { $tail.Add($ft[$i]); $sum += $ft[$i] }
        $fps = if ($sum -gt 0) { $tail.Count / ($sum / 1e6) } else { 0 }
        $sorted = $tail | Sort-Object -Descending
        $n1 = [math]::Max(1, [int]($sorted.Count / 100))
        $low1 = if ($sorted.Count) { 1e6 / (($sorted | Select -First $n1 | Measure -Average).Average) } else { 0 }
        $r = [pscustomobject]@{
            Case = $case; Alive = $alive; Frames = $tail.Count
            FPS = [math]::Round($fps, 2); Low1 = [math]::Round($low1, 2)
            GameCpuCores = [math]::Round(($cpu1 - $cpu0) / $wall, 2)
            SystemCpuPct = [math]::Round(($sysCpu.CounterSamples | Measure CookedValue -Average).Average, 1)
            Csv = $csv
        }
        $results += $r
        $r | Format-List | Out-String | Write-Host
        Start-Sleep 3
    }
} finally {
    [IO.File]::WriteAllText($settingsPath, $originalSettings)
    Remove-Item $backup -ErrorAction SilentlyContinue
}
$results | Export-Csv (Join-Path $out 'results.csv') -NoTypeInformation
$results | Format-Table Case, Alive, Frames, FPS, Low1, GameCpuCores, SystemCpuPct -AutoSize | Out-String | Write-Host
"results: $out"
