param([string]$Project,[ValidateSet('Debug','Release')][string]$Configuration='Release',[switch]$Force,[switch]$Check)
. "$PSScriptRoot\env.ps1"
Assert-GamePath
Assert-Sdk
if ($Project) { Assert-ModuleName $Project }
$target = if ($Force) {'Rebuild'} else {'Build'}
$verify = if ($Check) {'true'} else {'false'}
& $Dotnet msbuild scripts\plugins.proj -restore -m -nologo "-p:PluginName=$Project" "-p:Configuration=$Configuration" "-p:PluginTarget=$target" "-p:CheckPlugins=$verify"
if ($LASTEXITCODE) { throw '构建失败，请检查项目名称、引用与 NuGet 源。' }
