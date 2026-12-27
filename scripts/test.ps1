param([Parameter(Mandatory,Position=0)][string]$Project,[ValidateSet('Clean','Framework')][string]$Mode='Clean',[switch]$Fresh,
      [switch]$SkipBuild,[ValidateRange(10,600)][int]$TimeoutSec=120,[string]$Marker='')
. "$PSScriptRoot\env.ps1"
Assert-ModuleName $Project
if (!$SkipBuild) { & "$PSScriptRoot\build.ps1" -Project $Project }
& "$PSScriptRoot\sandbox.ps1" -Project $Project -Mode $Mode -Fresh:$Fresh
$box = Join-Path $Root ".sandbox\$Project-$Mode"
$log = "$box\BepInEx\LogOutput.log"
if (Test-Path -LiteralPath $log) { Rename-Item -LiteralPath $log -NewName ("log-" + [guid]::NewGuid() + '.log') }
if (!$Marker) { $Marker = "Loading [$Project " }
$game = Start-Process -FilePath "$box\Koikatu.exe" -WorkingDirectory $box -ArgumentList '-screen-fullscreen 0 -screen-width 1280 -screen-height 720' -PassThru
$end = (Get-Date).AddSeconds($TimeoutSec)
while ((Get-Date) -lt $end) {
    if ($game.HasExited) { throw "沙盒提前退出，退出码 $($game.ExitCode)" }
    if (Test-Path -LiteralPath $log) {
        $text = Get-Content -LiteralPath $log -Raw -Encoding utf8 -ErrorAction SilentlyContinue
        if ($text -and $text.Contains($Marker) -and $text.Contains('Chainloader startup complete')) {
            if ($text -match '(?im)^\[(Error|Fatal)\s*:') { throw "启动阶段有错误，请检查 $log" }
            Write-Host "启动检查通过，PID $($game.Id)。请在沙盒中验证功能，结束后退出。"
            return
        }
    }
    Start-Sleep -Milliseconds 500
}
throw "等待启动标记超时，请检查 $log 和沙盒窗口。"
