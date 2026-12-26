param(
    [Parameter(Mandatory = $true)]
    [string] $PackageDirectory,
    [ValidateSet('net48', 'net461')]
    [string] $Framework = 'net48'
)

$ErrorActionPreference = 'Stop'
$feed = (Resolve-Path $PackageDirectory).Path
$versionProps = [xml](Get-Content -Raw (Join-Path $PSScriptRoot '../../Directory.Build.props'))
$current = @($versionProps.Project.PropertyGroup.Version)[0]
$project = Join-Path $PSScriptRoot 'FrameworkConsumer.csproj'
$scratch = Join-Path ([System.IO.Path]::GetTempPath()) ("fetchly-framework-" + [guid]::NewGuid())
$packages = Join-Path $scratch 'packages'
$config = Join-Path $scratch 'nuget.config'
New-Item -ItemType Directory -Path $scratch | Out-Null

try {
    dotnet new nugetconfig --output $scratch
    if ($LASTEXITCODE -ne 0) { throw 'Could not create NuGet configuration' }
    dotnet nuget add source $feed --name local --configfile $config
    if ($LASTEXITCODE -ne 0) { throw 'Could not add local package source' }
    dotnet restore $project --packages $packages --configfile $config "-p:TargetFramework=$Framework"
    if ($LASTEXITCODE -ne 0) { throw "Restore failed for $Framework" }
    $expected = Join-Path $feed "Fetchly.$current.nupkg"
    $restored = Join-Path $packages "fetchly/$current/fetchly.$current.nupkg"
    if ((Get-FileHash $expected).Hash -ne (Get-FileHash $restored).Hash) {
        throw 'Restored Fetchly package does not match the local package'
    }
    if ($Framework -eq 'net48') {
        dotnet format $project --verify-no-changes --no-restore
        if ($LASTEXITCODE -ne 0) { throw 'Formatting failed for net48' }
    }
    dotnet build $project -c Release --no-restore "-p:TargetFramework=$Framework"
    if ($LASTEXITCODE -ne 0) { throw "Build failed for $Framework" }
    $runtime = Get-ItemProperty 'HKLM:\SOFTWARE\Microsoft\NET Framework Setup\NDP\v4\Full'
    Write-Host "Target: $Framework; installed .NET Framework release: $($runtime.Release)"
    & (Join-Path $PSScriptRoot "bin/Release/$Framework/FrameworkConsumer.exe")
    if ($LASTEXITCODE -ne 0) { throw "Execution failed for $Framework" }
}
finally {
    Remove-Item -LiteralPath $scratch -Recurse -Force
}
