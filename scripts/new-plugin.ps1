param([Parameter(Mandatory,Position=0)][string]$Name,[string]$Guid,[switch]$KKAPI)
. "$PSScriptRoot\env.ps1"
Assert-ModuleName $Name
if ($Guid -and $Guid -notmatch '^[a-zA-Z0-9_-]+(\.[a-zA-Z0-9_-]+)+$') { throw '请使用反向域名形式的 GUID。' }
$target = Join-Path $Root "src\$Name"
if (Test-Path -LiteralPath $target) {
    throw "项目已存在: $target"
}

if (-not $Guid) {
    $Guid = 'org.example.' + ($Name.ToLowerInvariant())
}
$namespace = "Mods.@$Name"
$tplDir = Join-Path $Root 'templates\KKPlugin'
if (-not (Test-Path -LiteralPath $tplDir)) {
    throw "找不到模板目录: $tplDir"
}

if ($KKAPI) {
    $depCode = '[BepInDependency("marco.kkapi")]'
    $refsXml = @(
        '  <!-- 引用游戏 BepInEx\plugins 中已安装的框架 DLL（只读，不复制到产物） -->',
        '  <ItemGroup>',
        '    <PluginReference Include="KKAPI.dll" />',
        '    <PluginReference Include="KK_BepisPlugins\ExtensibleSaveFormat.dll" />',
        '    <PluginReference Include="KK_BepisPlugins\Sideloader.dll" />',
        '  </ItemGroup>'
    ) -join "`r`n"
} else {
    $depCode = '// 依赖 KKAPI 时：加 [BepInDependency("marco.kkapi")]，并在 .csproj 中取消下面 PluginReference 的注释'
    $refsXml = @(
        '  <!-- 需要引用其它已安装插件时（例如 KKAPI），取消注释：',
        '  <ItemGroup>',
        '    <PluginReference Include="KKAPI.dll" />',
        '    <PluginReference Include="KK_BepisPlugins\ExtensibleSaveFormat.dll" />',
        '    <PluginReference Include="KK_BepisPlugins\Sideloader.dll" />',
        '  </ItemGroup>',
        '  -->'
    ) -join "`r`n"
}

New-Item -ItemType Directory -Path $target -Force | Out-Null
$utf8Bom = New-Object System.Text.UTF8Encoding($true)
$utf8NoBom = New-Object System.Text.UTF8Encoding($false)

foreach ($f in @(Get-ChildItem -LiteralPath $tplDir -File)) {
    $isCode = $f.Name -like '*.cs.tpl'
    $outName = ($f.Name -replace '\.tpl$', '') -replace '__NAME__', $Name
    $text = [System.IO.File]::ReadAllText($f.FullName, [System.Text.Encoding]::UTF8)
    $text = $text.Replace('__NAME__', $Name).Replace('__NAMESPACE__', $namespace).Replace('__GUID__', $Guid)
    $text = $text.Replace('// __KKAPI_DEPENDENCY__', $depCode).Replace('  <!-- __KKAPI_REFS__ -->', $refsXml)
    $text = $text.Replace("`r`n", "`n").Replace("`n", "`r`n")
    $outPath = Join-Path $target $outName
    if ($isCode) {
        [System.IO.File]::WriteAllText($outPath, $text, $utf8Bom)
    } else {
        [System.IO.File]::WriteAllText($outPath, $text, $utf8NoBom)
    }
}

Write-Host "已创建 src\$Name，GUID 为 $Guid"
