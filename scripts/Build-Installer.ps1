[CmdletBinding()]
param(
    [Parameter(Mandatory)]
    [ValidatePattern('\A(?:0|[1-9][0-9]*)\.(?:0|[1-9][0-9]*)\.(?:0|[1-9][0-9]*)\z')]
    [string] $Version,
    [string] $CompilerPath
)

$ErrorActionPreference = 'Stop'
if (($Version.Split('.') | Where-Object { [decimal] $_ -gt 65534 }).Count -ne 0) {
    throw 'Versionsbestandteile dürfen höchstens 65534 sein.'
}

if (-not $CompilerPath) {
    $CompilerPath = (Get-Command 'ISCC.exe' -ErrorAction SilentlyContinue | Select-Object -First 1 -ExpandProperty Source)
    if (-not $CompilerPath) {
        $CompilerPath = @(${env:ProgramFiles(x86)}, $env:ProgramFiles, "$env:LOCALAPPDATA\Programs") |
            Where-Object { $_ } |
            ForEach-Object { Join-Path $_ 'Inno Setup 6\ISCC.exe' } |
            Where-Object { Test-Path -LiteralPath $_ -PathType Leaf } |
            Select-Object -First 1
    }
}
if (-not $CompilerPath -or -not (Test-Path -LiteralPath $CompilerPath -PathType Leaf)) {
    throw 'ISCC.exe nicht gefunden. Installiere Inno Setup 6 oder übergib -CompilerPath.'
}
$CompilerPath = (Resolve-Path -LiteralPath $CompilerPath).Path

$root = Split-Path -Parent $PSScriptRoot
$project = Join-Path $root 'src\TimeTracker\TimeTracker.csproj'
$definition = Join-Path $root 'installer\TimeTracker.iss'
$artifacts = Join-Path $root 'artifacts'
$publish = Join-Path $artifacts ('.publish-' + [guid]::NewGuid().ToString('N'))
$output = Join-Path $artifacts 'installer'
$null = New-Item -ItemType Directory -Path $output -Force

try {
    dotnet publish $project -c Release -r win-x64 --self-contained -o $publish "-p:Version=$Version"
    if ($LASTEXITCODE -ne 0) { throw "dotnet publish meldet Exitcode $LASTEXITCODE." }

    & $CompilerPath '/Q' "/DAppVersion=$Version" "/DPublishPath=$publish" "/DOutputPath=$output" $definition
    if ($LASTEXITCODE -ne 0) { throw "Inno Setup meldet Exitcode $LASTEXITCODE." }

    $name = "TimeTracker-Setup-$Version-win-x64.exe"
    $setup = Join-Path $output $name
    $hash = (Get-FileHash -LiteralPath $setup -Algorithm SHA256).Hash.ToLowerInvariant()
    Set-Content -LiteralPath "$setup.sha256" -Value "$hash  $name`n" -Encoding ascii -NoNewline
    Write-Host "Installer: $setup"
} finally {
    if (Test-Path -LiteralPath $publish) { Remove-Item -LiteralPath $publish -Recurse -Force }
}
