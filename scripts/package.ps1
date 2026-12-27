param([Parameter(Mandatory,Position=0)][string]$Project)
. "$PSScriptRoot\env.ps1"
$dll = Get-ProjectDll $Project
Add-Type -AssemblyName System.IO.Compression.FileSystem
$tmp = Join-Path $Root ('obj\pack-' + [guid]::NewGuid())
$stage = Join-Path $tmp "BepInEx\plugins\$Project"
New-Item -ItemType Directory -Path $stage | Out-Null
Copy-Item -LiteralPath $dll -Destination $stage
$zip = Join-Path $Root "dist\$Project.zip"
$next = "$tmp.zip"
[IO.Compression.ZipFile]::CreateFromDirectory($tmp,$next)
Move-Item -LiteralPath $next -Destination $zip -Force
Write-Host "安装包 $zip（仅包含本项目主 DLL）"
