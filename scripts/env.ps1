$ErrorActionPreference = 'Stop'
$Root = Split-Path $PSScriptRoot -Parent
Set-Location -LiteralPath $Root
$GameDir = $env:KK_GAME_DIR
$Dotnet = Join-Path $Root '.tools\dotnet\dotnet.exe'
if (Test-Path -LiteralPath $Dotnet) { $env:DOTNET_ROOT = Split-Path $Dotnet } else { $Dotnet = 'dotnet.exe' }
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$env:DOTNET_NOLOGO = '1'
$env:DOTNET_CLI_UI_LANGUAGE = 'en-US'
function Assert-GamePath {
    if (!$GameDir -or ![IO.Path]::IsPathRooted($GameDir)) { throw '请设置环境变量 KK_GAME_DIR 为游戏根目录的绝对路径。' }
    $path = (Get-Item -LiteralPath $GameDir).FullName.TrimEnd('\') + '\'
    if ($path.StartsWith(($Root+'\'),[StringComparison]::OrdinalIgnoreCase) -or
        ($Root+'\').StartsWith($path,[StringComparison]::OrdinalIgnoreCase)) { throw '游戏与工作区必须分开存放。' }
    foreach ($file in 'Koikatu.exe','Koikatu_Data\Managed\Assembly-CSharp.dll','Koikatu_Data\Managed\UnityEngine.dll','BepInEx\core\BepInEx.dll','BepInEx\core\0Harmony.dll') {
        if (!(Test-Path -LiteralPath (Join-Path $GameDir $file) -PathType Leaf)) { throw "缺少游戏文件或 BepInEx 5 依赖 $file" }
    }
}
function Assert-Sdk {
    if (!(Get-Command $Dotnet -ErrorAction SilentlyContinue)) { throw '请安装 .NET 8 SDK。' }
    $ver = & $Dotnet --version
    if ($LASTEXITCODE -or $ver -notmatch '^8\.0\.') { throw '需要 .NET 8 SDK，只有运行时无法编译。' }
    Write-Host "SDK $ver"
}
function Assert-ModuleName([string]$Value) {
    if ($Value -notmatch '^[A-Za-z_][A-Za-z0-9_]*$' -or $Value -match '^(con|aux|nul|prn|com[0-9]|lpt[0-9])$') { throw '请输入合法的项目名，仅允许英文字母、数字和下划线，不能以数字开头。' }
}
function Get-ProjectDll([string]$Value) {
    Assert-ModuleName $Value
    $dll = Join-Path $Root "dist\$Value\$Value.dll"
    if (!(Test-Path -LiteralPath $dll -PathType Leaf)) { throw "缺少 $Value.dll，请先运行 build.cmd -Project $Value" }
    return $dll
}
