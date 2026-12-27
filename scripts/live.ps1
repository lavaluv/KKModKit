[CmdletBinding()]
param(
    [Parameter(Mandatory,Position=0)][string]$Project,
    [Parameter(Mandatory,Position=1)]
    [ValidateSet('start','prepare','ping','state','plugins','wait_title','enter_maker','exit_maker','reenter_maker','enter_h','exit_h','reenter_h','new','reload','unload','unload_all','quit')]
    [string]$Action,
    [Parameter(Position=2)][string]$Patch,
    [ValidateSet('Clean','Framework')][string]$Mode='Clean',
    [ValidateSet('female','male')][string]$Sex='female',
    [ValidateSet('normal','tpose')][string]$Pose='normal',
    [switch]$Camera,[switch]$Zipmod,[string]$Expected,[switch]$Fresh,[switch]$FullScreen4K,
    [ValidateRange(10,600)][int]$TimeoutSec=150
)
. "$PSScriptRoot\env.ps1"
Assert-ModuleName $Project
$Action=$Action.ToLowerInvariant()
$Mode=if ($Zipmod) { "Framework" } else { $Mode }
$dir=Join-Path $Root ".sandbox\$Project-$Mode-Tools"
if ($Zipmod) { $dir+="-Zipmod" }
$exe=Join-Path $dir 'Koikatu.exe'
if ($Action -in 'new','reload','unload') { Assert-ModuleName $Patch }
if ($Action -eq 'new') {
    $target=Join-Path $Root "hot\$Patch"
    if (Test-Path -LiteralPath $target) { throw '热补丁已存在。' }
    New-Item -ItemType Directory -Path $target | Out-Null
    foreach ($item in Get-ChildItem "$Root\templates\HotPatch" -Filter '*.tpl' -File) {
        $outFile=Join-Path $target $item.BaseName.Replace('__NAME__',$Patch)
        [IO.File]::WriteAllText($outFile,[IO.File]::ReadAllText($item.FullName).Replace('__NAME__',$Patch),[Text.UTF8Encoding]::new($true))
    }
    Write-Host "已创建 hot\$Patch"
    return
}
if ($Action -in 'start','prepare') {
    if ($Project -eq '_KKModKit') { throw '该名称由沙盒工具保留。' }
    if (Get-Process Koikatu -ErrorAction SilentlyContinue | Where-Object Path -eq $exe) { throw '调试沙盒正在运行。' }
    Assert-GamePath
    if ($Camera -and !(Test-Path -LiteralPath "$GameDir\BepInEx\plugins\LitJSON.dll" -PathType Leaf)) {
        throw '相机需要 BepInEx\plugins\LitJSON.dll。可省略 -Camera 启动其他工具。'
    }
    if ($Zipmod) {
        if (!$Expected) { throw 'Use zipmod.cmd' }
        Assert-Sdk
    } else { & "$PSScriptRoot\build.ps1" -Project $Project }
    $tools=@('DevTestPlugin','TestHarness')
    if ($Camera) { $tools+='HCameraPresets' }
    foreach ($name in $tools) {
        & $Dotnet build "sandbox-tools\$name\Kit$name.csproj" -c Release -nologo
        if ($LASTEXITCODE) { throw "工具构建失败 $name" }
    }
    & "$PSScriptRoot\sandbox.ps1" -Project $Project -Mode $Mode -Fresh:$Fresh -Tools -Zipmod:$Zipmod
    $dest="$dir\BepInEx\plugins\_KKModKit"
    if (Test-Path -LiteralPath $dest) {
        if ((Get-Item $dest).Attributes -band [IO.FileAttributes]::ReparsePoint) { throw '拒绝重定向工具目录。' }
        $previous=Join-Path $Root ('obj\previous-tools-'+[guid]::NewGuid())
        Move-Item -LiteralPath $dest -Destination $previous
    }
    New-Item -ItemType Directory -Path $dest -Force | Out-Null
    foreach ($name in $tools) {
        Copy-Item -LiteralPath "$Root\obj\sandbox-tools\Kit$name\Kit$name.dll" -Destination $dest
    }
    if ($Camera) { Copy-Item -LiteralPath "$GameDir\BepInEx\plugins\LitJSON.dll" -Destination $dest }
    Set-Content -LiteralPath "$dir\.kit-tools" -Value 'KKModKit' -Encoding ascii
    if ($Action -eq 'prepare') { return }
    $log="$dir\BepInEx\LogOutput.log"
    if (Test-Path -LiteralPath $log) { Rename-Item -LiteralPath $log -NewName ("tools-"+[guid]::NewGuid()+'.log') }
    $params=if($FullScreen4K){'-screen-fullscreen 1 -screen-width 3840 -screen-height 2160'}else{'-screen-fullscreen 0 -screen-width 1280 -screen-height 720'}
    $game=Start-Process -FilePath $exe -WorkingDirectory $dir -ArgumentList $params -PassThru
    $end=(Get-Date).AddSeconds($TimeoutSec)
    $ok=$false
    while ((Get-Date) -lt $end -and !$game.HasExited) {
        $txt=Get-Content -LiteralPath $log -Encoding utf8 -Raw -ErrorAction SilentlyContinue
        if ($txt -match '(?im)^\[(Error|Fatal)\s*:') { throw "启动报错，请检查 $log" }
        if ($txt -match 'SMOKE TEST OK' -and $txt -match 'TestHarness ready' -and $txt -match 'Chainloader startup complete' -and (!$Camera -or $txt -match 'Loading \[H Camera Presets ')) { $ok=$true; break }
        Start-Sleep -Milliseconds 400
    }
    if (!$ok) { throw "启动自检未通过，请检查 $log" }
    Write-Host "SMOKE TEST OK, PID $($game.Id)"
    $Action='state'
}
$game=Get-Process Koikatu -ErrorAction SilentlyContinue | Where-Object Path -eq $exe
if (!$game -or !(Test-Path -LiteralPath "$dir\.kit-tools")) { throw "请先执行 live.cmd $Project start，并确认 -Mode 一致。" }
$command=if ($Zipmod -and $Expected) { "zipmod $Expected" } else { $Action }
if ($Action -in 'enter_maker','reenter_maker') { $command="$Action $Sex $Pose" }
if ($Action -in 'enter_h','reenter_h') {
    foreach ($card in 'female\target.png','male\testm.png') {
        if (!(Test-Path -LiteralPath "$dir\UserData\chara\$card" -PathType Leaf)) { throw "请先提供沙盒测试卡 UserData\chara\$card" }
    }
}
if ($Action -eq 'reload') {
    Assert-GamePath
    Assert-Sdk
    & $Dotnet build "hot\$Patch\$Patch.csproj" -c Release -nologo
    if ($LASTEXITCODE) { throw '热补丁构建失败。' }
    New-Item -ItemType Directory -Path "$dir\hotpatch" -Force | Out-Null
    Copy-Item -LiteralPath "$Root\hotdist\$Patch\$Patch.dll" -Destination "$dir\hotpatch" -Force
    $command="hotload $Patch"
}
if ($Action -eq 'unload') { $command="unload $Patch" }
$id=[guid]::NewGuid().ToString('N')
$tmp=Join-Path $dir "$id.tmp"
$file=Join-Path $dir 'dev-harness.command'
$reply=Join-Path $dir 'dev-harness.result'
# Clear the previous reply before publishing the next command. The host
# atomically renames its completed response into this now vacant path.
[IO.File]::Delete($reply)
[IO.File]::WriteAllText($tmp,($id+[char]9+$command),[Text.UTF8Encoding]::new($false))
[IO.File]::Move($tmp,$file)
$end=(Get-Date).AddSeconds($TimeoutSec)
while ((Get-Date) -lt $end) {
    $lines=if ([IO.File]::Exists($reply)) { [IO.File]::ReadAllLines($reply) } else { $null }
    if ($lines.Count -ge 3 -and $lines[0] -eq "id=$id") {
        if ($lines[1] -ne 'status=ok') { throw $lines[2] }
        Write-Host $lines[2].Substring(8)
        if ($Action -eq 'quit' -and !$game.WaitForExit(15000)) { throw '进程尚未退出，请检查窗口。' }
        return
    }
    if ($game.HasExited) { throw '沙盒进程已退出。' }
    Start-Sleep -Milliseconds 150
}
throw "命令超时 $Action"
