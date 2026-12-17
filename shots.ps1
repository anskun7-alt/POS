# Draws every screen to shots, with demo data, without opening a window.
param([string]$Out = "$PSScriptRoot\shots", [int]$W = 1366, [int]$H = 768)
dotnet build "$PSScriptRoot\tools\Shots" -v q --nologo 2>$null | Select-String 'error|Build' | Select-Object -Unique -First 20 | ForEach-Object Line
if ($LASTEXITCODE) { throw 'The build failed: no new pictures.' }
& "$PSScriptRoot\tools\Shots\bin\Debug\net10.0-windows\Shots.exe" $Out $W $H 2>&1 | Select-Object -First 40