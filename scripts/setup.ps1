. "$PSScriptRoot\env.ps1"
Assert-GamePath
Assert-Sdk
foreach ($folder in 'src','zipmods','dist','obj','.tools','.reference','.sandbox') {
    New-Item -ItemType Directory -Path (Join-Path $Root $folder) -Force | Out-Null
}
Write-Host '环境检查通过。请用 new-plugin.cmd 或 zipmod.cmd 创建项目。'
