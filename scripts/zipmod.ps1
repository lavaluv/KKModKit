[CmdletBinding()]
param([Parameter(Mandatory,Position=0)][string]$Project,
 [Parameter(Mandatory,Position=1)][ValidateSet('new','bundle','check','build','deploy','start','remove')][string]$Action,
 [string]$Guid,[string]$Author,[switch]$Fresh,[switch]$Camera)
. "$PSScriptRoot\env.ps1"
Assert-ModuleName $Project
$src="$Root\zipmods\$Project"
$data="$src\abdata"
$manifest="$src\manifest.xml"
function Assert-Local($path) {
    while ($path -and $path -ne $Root) {
        $item=Get-Item -LiteralPath $path -Force -ErrorAction SilentlyContinue
        if ($item -and ($item.Attributes -band [IO.FileAttributes]::ReparsePoint)) { throw "拒绝联接 $path" }
        $path=Split-Path $path -Parent
    }
}
function Get-Assets($path) {
    foreach ($item in Get-ChildItem -LiteralPath $path -Force) {
        if ($item.Attributes -band ([IO.FileAttributes]::ReparsePoint -bor [IO.FileAttributes]::Hidden -bor [IO.FileAttributes]::System) -or $item.Name.StartsWith('.')) { throw "拒绝隐藏或链接资源 $item" }
        if ($item.PSIsContainer) { Get-Assets $item.FullName } else { $item }
    }
}
function Assert-Guid($value) {
    if ($value -cnotmatch '^[a-zA-Z0-9][a-zA-Z0-9._-]+$') { throw '请指定唯一 -Guid，使用英文、数字、点、横线或下划线。' }
}
Assert-Local $manifest
Assert-Local $data
if ($Action -eq 'new') {
    Assert-Guid $Guid
    if (!$Author -or !$Author.Trim() -or $Author -match '[\r\n]') { throw '请指定公开署名 -Author' }
    if (Test-Path -LiteralPath $src) { throw '项目已存在。' }
    New-Item -Type Directory -Path $data,"$src\Assets" | Out-Null
    $xml=[IO.File]::ReadAllText("$Root\templates\Zipmod\manifest.xml.tpl").Replace('__GUID__',$Guid).Replace('__NAME__',$Project).Replace('__AUTHOR__',[Security.SecurityElement]::Escape($Author))
    [IO.File]::WriteAllText($manifest,$xml)
    Write-Host "已创建 $src"
    return
}
$box="$Root\.sandbox\$Project-Framework-Tools-Zipmod"
$installed="$box\mods\$Project.zipmod"
if ($Action -eq 'remove') {
    Assert-GamePath
    Assert-Local $installed
    Assert-Local "$box\.kit-ready"
    if ((Get-Process Koikatu -ErrorAction SilentlyContinue | Where-Object Path -eq "$box\Koikatu.exe") -or [IO.File]::ReadAllText("$box\.kit-ready").Trim() -ne $GameDir) { throw '请确认沙盒路径并先关闭游戏。' }
    if (!(Test-Path -LiteralPath $installed -PathType Leaf)) { throw '没有已安装文件。' }
    Remove-Item -LiteralPath $installed
    Write-Host "已卸载 $installed"
    return
}
$doc=New-Object Xml.XmlDocument
$doc.XmlResolver=$null
$settings=New-Object Xml.XmlReaderSettings
$settings.DtdProcessing='Prohibit'
$reader=[Xml.XmlReader]::Create($manifest,$settings)
try { $doc.Load($reader) } finally { $reader.Dispose() }
if (!$doc.SelectSingleNode('/manifest[@schema-ver="1"]')) { throw '需要 manifest schema-ver 1' }
foreach ($key in 'guid','name','version','author') {
    $nodes=$doc.SelectNodes("/manifest/$key")
    if ($nodes.Count -ne 1 -or !$nodes[0].InnerText.Trim()) { throw "清单字段缺失或重复 $key" }
}
$id=$doc.manifest.guid
Assert-Guid $id
if ($doc.manifest.version -notmatch '^\d+(\.\d+){1,3}([+-][a-z0-9._-]+)?$') { throw '版本格式示例 1.0.0' }
if ($doc.manifest.game -and !(@($doc.manifest.game) -match '^(Koikatu|Koikatsu|コイカツ)$')) { throw '清单未支持 Koikatu' }
if ($Action -eq 'bundle') {
    $unity=$env:KK_UNITY_EXE
    if (!$unity -or !(Test-Path -LiteralPath $unity -PathType Leaf)) { throw '请将 KK_UNITY_EXE 设为 Unity 5.6.2f1 的 Unity.exe' }
    if ((Get-Item -LiteralPath $unity).VersionInfo.ProductVersion -notlike '5.6.2*') { throw '请使用 Unity 5.6.2f1' }
    $assets="$src\Assets"
    Assert-Local $assets
    $files=@(Get-Assets $assets)
    if (!($files | Where-Object Extension -ne '.meta')) { throw 'Assets 为空。' }
    $tmp="$Root\obj\unity-$Project-$([guid]::NewGuid())"
    Assert-Local $tmp
    $target="$data\$($id.ToLowerInvariant())\content.unity3d"
    Assert-Local $target
    New-Item -Type Directory -Path "$tmp\Assets\Editor","$tmp\ProjectSettings" | Out-Null
    foreach ($f in $files) {
        if ($f.Extension -notin '.meta','.png','.tga','.jpg','.psd','.fbx','.obj','.mat','.prefab','.asset','.anim','.controller','.wav','.ogg','.txt','.bytes','.shader','.cginc','.json') { throw "不支持该 Unity 源文件 $f" }
        $out="$tmp\Assets\Content"+$f.FullName.Substring($assets.Length)
        [IO.Directory]::CreateDirectory((Split-Path $out)) | Out-Null
        Copy-Item -LiteralPath $f.FullName -Destination $out
    }
    Copy-Item -LiteralPath "$Root\templates\Zipmod\Build.cs.tpl" -Destination "$tmp\Assets\Editor\KitBundle.cs"
    $proc=Start-Process $unity -ArgumentList "-batchmode -quit -projectPath ""$tmp"" -executeMethod KitBundle.Build -logFile ""$tmp\unity.log""" -Wait -PassThru
    if ($proc.ExitCode -or !(Test-Path -LiteralPath "$tmp\Output\content.unity3d")) { throw "Unity 构建失败 $tmp\unity.log" }
    [IO.Directory]::CreateDirectory((Split-Path $target)) | Out-Null
    Copy-Item -LiteralPath "$tmp\Output\content.unity3d" -Destination $target -Force
    Write-Host "AssetBundle $target"
    return
}
$files=@(Get-Assets $data)
if (!$files.Count) { throw 'abdata 不能为空，请添加资源或先运行 bundle。' }
$names=@('manifest.xml')
foreach ($f in $files) {
    if (!$f.Length -or $f.Extension -cnotin '.unity3d','.png','.csv') { throw "仅允许非空 .unity3d、.png 和 .csv 文件 $f" }
    if ($f.Extension -ne '.csv') {
        $stream=$f.OpenRead()
        $b=New-Object byte[] 8
        try { $null=$stream.Read($b,0,8) } finally { $stream.Dispose() }
        if (($f.Extension -eq '.png' -and [BitConverter]::ToString($b) -ne '89-50-4E-47-0D-0A-1A-0A') -or ($f.Extension -eq '.unity3d' -and [Text.Encoding]::ASCII.GetString($b) -notmatch '^Unity(FS|Raw|Web)')) { throw "资源文件头错误 $f" }
    }
    $names+=$f.FullName.Substring($src.Length+1).Replace('\','/')
}
Write-Host "$id $($doc.manifest.version) assets=$($files.Count)"
if ($Action -eq 'check') { return }
$seven="$Root\.tools\7z.exe"
if (!(Test-Path -LiteralPath $seven)) { $seven=(Get-Command 7z.exe -CommandType Application -ErrorAction SilentlyContinue).Source }
if (!$seven) { $seven=Join-Path $env:ProgramFiles '7-Zip\7z.exe' }
if (!(Test-Path -LiteralPath $seven -PathType Leaf)) { throw '请安装 7-Zip 或把 7z.exe 和 7z.dll 放入 .tools。' }
$package="$Root\dist\$Project.zipmod"
Assert-Local $package
[IO.Directory]::CreateDirectory("$Root\dist") | Out-Null
$temp="$package.$([guid]::NewGuid()).tmp"
Push-Location -LiteralPath $src
try {
    & $seven a -tzip -mx=0 $temp manifest.xml abdata | Out-Null
    if ($LASTEXITCODE) { throw '7-Zip 打包失败。' }
    & $seven t $temp | Out-Null
    if ($LASTEXITCODE) { throw 'ZIP 校验失败。' }
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $zip=[IO.Compression.ZipFile]::OpenRead($temp)
    try {
        $actual=@($zip.Entries | Where-Object Name | ForEach-Object FullName)
        if (Compare-Object $names $actual -CaseSensitive) { throw '归档清单与资源不符。' }
    } finally { $zip.Dispose() }
    if ([IO.File]::Exists($package)) { [IO.File]::Replace($temp,$package,"$temp.old"); [IO.File]::Delete("$temp.old") }
    else { [IO.File]::Move($temp,$package) }
} finally { Pop-Location; if ([IO.File]::Exists($temp)) { [IO.File]::Delete($temp) } }
Write-Host $package
if ($Action -eq 'build') { return }
Assert-Local $installed
$op=if ($Action -eq 'deploy') { 'prepare' } else { 'start' }
& "$PSScriptRoot\live.ps1" -Project $Project -Action $op -Zipmod -Fresh:$Fresh -Camera:$Camera -Expected "$id $($doc.manifest.version)"
