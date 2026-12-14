param(
    [string]$SdrSharpSdkDir = (Join-Path $env:USERPROFILE 'Desktop\sdrplugins')
)

$ErrorActionPreference = 'Stop'
Push-Location $PSScriptRoot
try {
    dotnet build .\SDRSharp.FT8Decoder.sln -c Release -m:1 --disable-build-servers "-p:SdrSharpSdkDir=$SdrSharpSdkDir"
    if ($LASTEXITCODE -ne 0) { throw 'Release build failed.' }
    dotnet .\Tests\bin\Release\net9.0-windows\Tests.dll
    if ($LASTEXITCODE -ne 0) { throw 'FT8 checks failed.' }

    $output = Join-Path $PSScriptRoot 'dist'
    $plugins = Join-Path $output 'Plugins'
    New-Item -ItemType Directory -Force -Path $plugins | Out-Null
    $dll = 'SDRSharp.FT8Decoder.dll'
    Copy-Item -LiteralPath ".\SDRSharp.FT8Decoder\bin\Release\net9.0-windows\$dll" -Destination $plugins -Force
    # Keep relative README links usable after extracting the package. Only
    # include named files so local logs and SDK assemblies never get bundled.
    $docs = @(
        'README.md', 'LICENSE', 'THIRD-PARTY-NOTICES.txt', 'docs/reference.md',
        'docs/screenshots/decoder.png', 'docs/screenshots/details.png', 'docs/screenshots/settings.png',
        'docs/screenshots/distance.png', 'docs/screenshots/snr.png', 'docs/screenshots/query.png'
    )
    New-Item -ItemType Directory -Force -Path (Join-Path $output 'docs\screenshots') | Out-Null
    foreach ($entry in $docs) {
        Copy-Item -LiteralPath $entry -Destination (Join-Path $output $entry) -Force
    }

    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $zip = Join-Path $output 'SDRSharp.FT8Decoder-1921.zip'
    $stream = [IO.File]::Open($zip, [IO.FileMode]::Create)
    try {
        $archive = [IO.Compression.ZipArchive]::new($stream, [IO.Compression.ZipArchiveMode]::Create)
        try {
            foreach ($entry in (@("Plugins/$dll") + $docs)) {
                [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive, (Join-Path $output $entry), $entry) | Out-Null
            }
        } finally { $archive.Dispose() }
    } finally { $stream.Dispose() }
    Get-FileHash -LiteralPath $zip
} finally {
    Pop-Location
}
