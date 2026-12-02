$ErrorActionPreference = 'Stop'

$root = Split-Path -Parent $PSScriptRoot
$project = Join-Path $root 'src/TimeTracker/TimeTracker.csproj'
$artifacts = Join-Path $root 'artifacts'
$staging = Join-Path $artifacts ('.tour-preview-' + [guid]::NewGuid().ToString('N'))
$publish = Join-Path $staging 'publish'
$zip = Join-Path $artifacts 'TimeTracker-TourPreview-win-x64.zip'

try {
    dotnet publish $project -c Release -r win-x64 --self-contained -o $publish --artifacts-path (Join-Path $staging 'build') `
        -p:TourPreview=true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:DebugType=None
    if ($LASTEXITCODE -ne 0) {
        throw "dotnet publish meldet Exitcode $LASTEXITCODE."
    }

    $exe = Join-Path $publish 'TimeTracker-TourPreview.exe'
    Move-Item -LiteralPath (Join-Path $publish 'TimeTracker.exe') -Destination $exe
    $contents = @($exe) + (@('LICENSE', 'THIRD-PARTY-NOTICES.txt', 'licenses') | ForEach-Object { Join-Path $publish $_ })
    Compress-Archive -LiteralPath $contents -DestinationPath $zip -Force
    Write-Host "Vorschau: $zip"
} finally {
    if (Test-Path -LiteralPath $staging) { Remove-Item -LiteralPath $staging -Recurse -Force }
}
