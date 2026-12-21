param(
    [Parameter(Mandatory = $true)]
    [string] $PackageDirectory
)

$ErrorActionPreference = 'Stop'
$feed = (Resolve-Path $PackageDirectory).Path
$project = Join-Path $PSScriptRoot 'PackageConsumer.csproj'
$scratch = Join-Path ([System.IO.Path]::GetTempPath()) ("fetchly-consumer-" + [guid]::NewGuid())
$packages = Join-Path $scratch 'packages'
$config = Join-Path $scratch 'nuget.config'
New-Item -ItemType Directory -Path $scratch | Out-Null

function Build-Consumer([string] $version, [string] $asset) {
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
    dotnet new nugetconfig --output $scratch
    if ($LASTEXITCODE -ne 0) { throw 'Could not create NuGet configuration' }
    dotnet nuget add source $feed --name local --configfile $config
    if ($LASTEXITCODE -ne 0) { throw 'Could not add local package source' }
    foreach ($asset in @('auto', 'netstandard2.0', 'netstandard2.1')) {
        Build-Consumer '1.0.0-preview.1' $asset
        if ($asset -eq 'auto') {
            $expected = Join-Path $feed 'Fetchly.1.0.0-preview.1.nupkg'
            $restored = Join-Path $packages 'fetchly/1.0.0-preview.1/fetchly.1.0.0-preview.1.nupkg'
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

    Build-Consumer '0.2.0' 'auto'
    Run-Consumer '.NETCoreApp,Version=v8.0' 0
    $newAssembly = Join-Path $packages 'fetchly/1.0.0-preview.1/lib/net8.0/Fetchly.dll'
    Copy-Item $newAssembly (Join-Path $PSScriptRoot 'bin/Release/net8.0/Fetchly.dll') -Force
    Run-Consumer '.NETCoreApp,Version=v8.0' 1
}
finally {
    Remove-Item -LiteralPath $scratch -Recurse -Force
}
