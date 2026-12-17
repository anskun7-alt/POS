# Tests, then makes CornerTill-ready\CornerTill.exe: one file that runs on any 64-bit Windows 10/11 PC
# (nothing else to install), and checks that the finished file can run.
$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
dotnet test CornerTill.Tests --nologo -v q
if ($LASTEXITCODE) { throw 'Tests failed: nothing was made.' }
dotnet publish CornerTill.Pos -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -p:DebugType=none -o CornerTill-ready --nologo -v q
if ($LASTEXITCODE) { throw 'The build failed.' }
$p = Start-Process CornerTill-ready\CornerTill.exe -ArgumentList '--check' -PassThru -Wait
if ($p.ExitCode) { throw "The finished program does not start (code $($p.ExitCode))." }
"Ready: $PSScriptRoot\CornerTill-ready\CornerTill.exe"