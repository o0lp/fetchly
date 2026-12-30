param(
    [Parameter(Mandatory = $true)]
    [string] $PackageDirectory
)

$ErrorActionPreference = 'Stop'
$feed = (Resolve-Path $PackageDirectory).Path
$versionProps = [xml](Get-Content -Raw (Join-Path $PSScriptRoot '../../Directory.Build.props'))
$current = @($versionProps.Project.PropertyGroup.Version)[0]
$project = Join-Path $PSScriptRoot 'PackageConsumer.csproj'
$scratch = Join-Path ([System.IO.Path]::GetTempPath()) ("fetchly-consumer-" + [guid]::NewGuid())
$packages = Join-Path $scratch 'packages'
$config = Join-Path $scratch 'nuget.config'
$publishedScratch = Join-Path $scratch 'published'
New-Item -ItemType Directory -Path $scratch, $publishedScratch | Out-Null

function Build-Consumer([string] $version, [string] $asset, [switch] $FromNuGet) {
    $root = if ($FromNuGet) { $publishedScratch } else { $scratch }
    $packages = Join-Path $root 'packages'
    $config = Join-Path $root 'nuget.config'
    dotnet restore $project --packages $packages --configfile $config "-p:ConsumerVersion=$version" "-p:ConsumerAsset=$asset"
    if ($LASTEXITCODE -ne 0) { throw "Consumer restore failed: $version $asset" }
    dotnet build $project -c Release --no-restore -t:Rebuild "-p:ConsumerVersion=$version" "-p:ConsumerAsset=$asset"
    if ($LASTEXITCODE -ne 0) { throw "Consumer build failed: $version $asset" }
}

function Run-Consumer([string] $framework, [int] $major) {
    $assembly = Join-Path $PSScriptRoot 'bin/Release/net8.0/PackageConsumer.dll'
    dotnet $assembly $framework $major
    if ($LASTEXITCODE -ne 0) { throw "Consumer execution failed: $framework version $major" }
}

try {
    dotnet new nugetconfig --output $publishedScratch
    if ($LASTEXITCODE -ne 0) { throw 'Could not create NuGet configuration' }
    # NuGet.org may already have this version, so Fetchly is only ever restored from the local feed.
    @"
<configuration>
  <packageSources>
    <clear />
    <add key="local" value="$feed" />
    <add key="nuget" value="https://api.nuget.org/v3/index.json" />
  </packageSources>
  <packageSourceMapping>
    <packageSource key="local"><package pattern="Fetchly" /></packageSource>
    <packageSource key="nuget"><package pattern="*" /></packageSource>
  </packageSourceMapping>
</configuration>
"@ | Set-Content $config
    foreach ($asset in @('auto', 'netstandard2.0', 'netstandard2.1')) {
        Build-Consumer $current $asset
        if ($asset -eq 'auto') {
            $expected = Join-Path $feed "Fetchly.$current.nupkg"
            $restored = Join-Path $packages "fetchly/$current/fetchly.$current.nupkg"
            if ((Get-FileHash $expected).Hash -ne (Get-FileHash $restored).Hash) {
                throw 'Restored Fetchly package does not match the local package'
            }
            dotnet format $project --verify-no-changes --no-restore
            if ($LASTEXITCODE -ne 0) { throw 'Consumer formatting failed' }
        }
        $framework = switch ($asset) {
            'auto' { '.NETCoreApp,Version=v8.0' }
            'netstandard2.0' { '.NETStandard,Version=v2.0' }
            'netstandard2.1' { '.NETStandard,Version=v2.1' }
        }
        Run-Consumer $framework 1
    }

    # Callers compiled against each published version must keep working when only the assembly is replaced.
    foreach ($published in @('0.2.0', '1.0.0', '1.1.0', '1.2.0')) {
        Build-Consumer $published 'auto' -FromNuGet
        Run-Consumer '.NETCoreApp,Version=v8.0' ([version] $published).Major
        $newAssembly = Join-Path $packages "fetchly/$current/lib/net8.0/Fetchly.dll"
        $output = Join-Path $PSScriptRoot 'bin/Release/net8.0/Fetchly.dll'
        Copy-Item $newAssembly $output -Force
        if ((Get-FileHash $newAssembly).Hash -ne (Get-FileHash $output).Hash) { throw 'Assembly was not replaced' }
        Run-Consumer '.NETCoreApp,Version=v8.0' ([version] $current).Major
    }
}
finally {
    Remove-Item -LiteralPath $scratch -Recurse -Force
}
