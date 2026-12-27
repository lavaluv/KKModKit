param([Parameter(Mandatory,Position=0)][string]$Project,[ValidateSet('Clean','Framework')][string]$Mode='Clean',[switch]$Fresh,[switch]$Tools,[switch]$Zipmod)
. "$PSScriptRoot\env.ps1"
Assert-GamePath
if ($Zipmod) {
    Assert-ModuleName $Project
    if (!$Tools -or $Mode -ne 'Framework') { throw 'Use zipmod.cmd' }
} else { $dll = Get-ProjectDll $Project }
$homeDir = Join-Path $Root '.sandbox'
$box = Join-Path $homeDir "$Project-$Mode"
if ($Tools) { $box += "-Tools" }
if ($Zipmod) { $box += "-Zipmod" }
if (Get-Process -Name Koikatu -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq "$box\Koikatu.exe" }) { throw '请先关闭该项目的沙盒。' }
foreach ($path in $homeDir,$box) {
    if ((Test-Path -LiteralPath $path) -and ((Get-Item -LiteralPath $path -Force).Attributes -band [IO.FileAttributes]::ReparsePoint)) { throw "拒绝写入联接目录 $path" }
}
if (Test-Path -LiteralPath $box) {
    if (!(Test-Path -LiteralPath "$box\.kit-ready")) { throw '目录未完成初始化，请手动将它改名归档。' }
    if ($Fresh) {
        Rename-Item -LiteralPath $box -NewName ((Split-Path $box -Leaf) + "-" + [guid]::NewGuid())
    } elseif ((Get-Content -LiteralPath "$box\.kit-ready" -Encoding utf8 -Raw).Trim() -ne $GameDir) {
        throw '游戏路径已改变，请加 -Fresh 新建沙盒。'
    }
}
if (!(Test-Path -LiteralPath $box)) {
    foreach ($item in 'abdata','winhttp.dll','doorstop_config.ini') {
        if (!(Test-Path -LiteralPath "$GameDir\$item")) { throw "缺少 $item" }
    }
    New-Item -ItemType Directory -Path "$box\BepInEx\plugins","$box\BepInEx\patchers","$box\UserData","$box\mods" | Out-Null
    foreach ($item in 'Koikatu.exe','winhttp.dll','doorstop_config.ini','version') {
        if (Test-Path -LiteralPath "$GameDir\$item" -PathType Leaf) { Copy-Item -LiteralPath "$GameDir\$item" -Destination $box }
    }
    Copy-Item -LiteralPath "$GameDir\BepInEx\core" -Destination "$box\BepInEx" -Recurse
    & robocopy.exe "$GameDir\Koikatu_Data" "$box\Koikatu_Data" /E /XJ /R:0 /W:0 /XF *.log output_log.txt /NFL /NDL /NJH /NJS | Out-Null
    if ($LASTEXITCODE -ge 8) { throw '复制游戏运行目录失败。' }
    New-Item -ItemType Junction -Path "$box\abdata" -Target "$GameDir\abdata" | Out-Null
    if ($Mode -eq 'Framework') {
        $deps = @('KKAPI.dll','KKAPI.NativeHelper.dll','KK_BepisPlugins\ExtensibleSaveFormat.dll',
            'KK_BepisPlugins\Sideloader.dll','KK_BepisPlugins\ICSharpCode.SharpZipLib.dll',
            'XUnity.ResourceRedirector\XUnity.ResourceRedirector.BepInEx.dll','XUnity.ResourceRedirector\XUnity.ResourceRedirector.dll')
        foreach ($dep in $deps) {
            $source = "$GameDir\BepInEx\plugins\$dep"
            if (Test-Path -LiteralPath $source -PathType Leaf) {
                $dest = "$box\BepInEx\plugins\$dep"
                New-Item -ItemType Directory -Path (Split-Path $dest) -Force | Out-Null
                Copy-Item -LiteralPath $source -Destination $dest
            } elseif ($dep -in 'KKAPI.dll','KK_BepisPlugins\ExtensibleSaveFormat.dll','KK_BepisPlugins\Sideloader.dll') {
                throw "缺少框架依赖 $dep"
            }
        }
    }
    Set-Content -LiteralPath "$box\.kit-ready" -Value $GameDir -Encoding utf8
}
foreach ($folder in 'BepInEx','BepInEx\plugins',"BepInEx\plugins\$Project","BepInEx\plugins\$Project\$Project.dll") {
    $path = Join-Path $box $folder
    if ((Test-Path -LiteralPath $path) -and ((Get-Item -LiteralPath $path -Force).Attributes -band [IO.FileAttributes]::ReparsePoint)) { throw '沙盒插件目录或文件不可重定向。' }
}
if ($Zipmod) {
    $dest="$box\mods\$Project.zipmod"
    foreach ($p in "$box\mods",$dest) {
        if ((Get-Item -LiteralPath $p -Force -ErrorAction SilentlyContinue).Attributes -band [IO.FileAttributes]::ReparsePoint) { throw 'Invalid sandbox path' }
    }
    if (!(Test-Path -LiteralPath "$box\mods" -PathType Container)) { throw 'Missing mods directory' }
    Copy-Item -LiteralPath "$Root\dist\$Project.zipmod" -Destination $dest -Force
    Write-Host $dest
    return
}
$target = "$box\BepInEx\plugins\$Project"
New-Item -ItemType Directory -Path $target -Force | Out-Null
Copy-Item -LiteralPath $dll -Destination $target -Force
Write-Host "已部署 $box"
