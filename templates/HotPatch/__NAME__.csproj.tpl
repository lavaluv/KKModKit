<Project Sdk="Microsoft.NET.Sdk">

  <PropertyGroup>
    <AssemblyName>__NAME__</AssemblyName>
    <RootNamespace>KKModKit.HotPatch</RootNamespace>
    <Version>1.0.0</Version>
    <!-- 热补丁产物放在 hotdist\，不会作为 BepInEx 插件挂进沙盒 -->
    <OutputPath>$(MSBuildThisFileDirectory)..\..\hotdist\$(MSBuildProjectName)\</OutputPath>
  </PropertyGroup>

</Project>
