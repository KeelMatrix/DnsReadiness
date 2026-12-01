#requires -Version 7.4
param([Parameter(Mandatory)][string]$Feed, [Parameter(Mandatory)][string]$Work)
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
$env:KEELMATRIX_NO_TELEMETRY = '1'
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$feedPath = (Resolve-Path $Feed).Path
$commit = (git -C "$PSScriptRoot/.." rev-parse HEAD).Trim()
New-Item -ItemType Directory -Path $Work -ErrorAction Stop | Out-Null
$workPath = (Resolve-Path $Work).Path
$cacheBefore = $env:NUGET_PACKAGES
try {
    $env:NUGET_PACKAGES = Join-Path $workPath 'packages'
    $escapedFeed = [Security.SecurityElement]::Escape($feedPath)
    @"
<configuration>
  <packageSources><clear/><add key="candidate" value="$escapedFeed"/><add key="nuget.org" value="https://api.nuget.org/v3/index.json"/></packageSources>
  <packageSourceMapping>
    <packageSource key="candidate"><package pattern="KeelMatrix.DnsReadiness"/></packageSource>
    <packageSource key="nuget.org"><package pattern="*"/></packageSource>
  </packageSourceMapping>
</configuration>
"@ | Set-Content (Join-Path $workPath 'NuGet.config')
    # This project must consume packages without importing the source repository's props.
    '<Project />' | Set-Content (Join-Path $workPath 'Directory.Build.props')
    '<Project />' | Set-Content (Join-Path $workPath 'Directory.Packages.props')
    foreach ($target in 'net10.0','netstandard2.0') {
        $dir = New-Item -ItemType Directory (Join-Path $workPath $target)
        Copy-Item "$PSScriptRoot/consumer/Program.cs" $dir
        @"
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <OutputType>Exe</OutputType><TargetFramework>$target</TargetFramework><LangVersion>latest</LangVersion>
    <Nullable>enable</Nullable><CopyLocalLockFileAssemblies>true</CopyLocalLockFileAssemblies>
    <GenerateDependencyFile>true</GenerateDependencyFile><TreatWarningsAsErrors>true</TreatWarningsAsErrors>
  </PropertyGroup>
  <ItemGroup><PackageReference Include="KeelMatrix.DnsReadiness" Version="[0.1.0]" /></ItemGroup>
</Project>
"@ | Set-Content "$dir/Consumer.csproj"
        dotnet restore "$dir/Consumer.csproj" --configfile "$workPath/NuGet.config"
        dotnet build "$dir/Consumer.csproj" -c Release --no-restore
        $out = "$dir/bin/Release/$target"
        $asset = if ($target -eq 'netstandard2.0') { '.NETStandard,Version=v2.0' } else { '.NETCoreApp,Version=v8.0' }
        foreach ($major in 10,11) {
            $json = @{runtimeOptions=@{tfm="net$major.0";framework=@{name='Microsoft.NETCore.App';version="$major.0.0"}}}
            $json | ConvertTo-Json -Depth 4 | Set-Content "$out/host.runtimeconfig.json"
            dotnet exec --runtimeconfig "$out/host.runtimeconfig.json" "$out/Consumer.dll" $asset $commit
        }
    }
} finally { $env:NUGET_PACKAGES = $cacheBefore }
