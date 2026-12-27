param([ValidatePattern('^[A-Za-z0-9_][A-Za-z0-9_.-]*$')][string]$Assembly='Assembly-CSharp')
. "$PSScriptRoot\env.ps1"
Assert-GamePath
Assert-Sdk
$source = Join-Path $GameDir "Koikatu_Data\Managed\$Assembly.dll"
if (!(Test-Path -LiteralPath $source -PathType Leaf)) { throw "未找到 $Assembly.dll" }
$tool = Join-Path $Root '.tools\tools\ilspycmd.exe'
if (!(Test-Path -LiteralPath $tool)) {
    & $Dotnet tool install ilspycmd --version 8.2.0.7535 --tool-path .tools\tools
    if ($LASTEXITCODE) { throw 'ilspycmd 安装失败。' }
}
$env:DOTNET_ROLL_FORWARD='Major'
$folder = Join-Path $Root ".reference\decompiled\$Assembly"
if (Test-Path -LiteralPath $folder) { throw '输出目录已存在，请先将已有结果另存。' }
New-Item -ItemType Directory -Path $folder | Out-Null
& $tool --disable-updatecheck -p -o $folder $source
if ($LASTEXITCODE -or !(Get-ChildItem -LiteralPath $folder -File -Recurse -Filter '*.cs')) { throw '未生成有效源码。' }
Write-Host "本地参考目录 $folder"
