# Baut tunnel.dex aus Tunnel.java. Nur noetig, wenn sich Tunnel.java aendert; die fertige Datei liegt im Projekt.
# Braucht ein JDK und die Android Build-Tools: bauen.ps1 -Jdk <Ordner> -BuildTools <Ordner>
param([Parameter(Mandatory)][string]$Jdk, [Parameter(Mandatory)][string]$BuildTools)
$ErrorActionPreference = 'Stop'
$out = Join-Path ([IO.Path]::GetTempPath()) 'tunnel-bau'; if (Test-Path $out) { Remove-Item $out -Recurse -Force }; New-Item -ItemType Directory $out | Out-Null
& "$Jdk\bin\javac.exe" --release 11 -encoding UTF-8 -d $out (Join-Path $PSScriptRoot 'Tunnel.java'); if ($LASTEXITCODE) { throw 'javac' }
& "$Jdk\bin\java.exe" -cp "$BuildTools\lib\d8.jar" com.android.tools.r8.D8 --release --min-api 30 --lib $Jdk --output $out (Get-ChildItem $out -Filter *.class | ForEach-Object FullName); if ($LASTEXITCODE) { throw 'd8' }
Copy-Item "$out\classes.dex" (Join-Path $PSScriptRoot 'tunnel.dex') -Force; Remove-Item $out -Recurse -Force
Get-Item (Join-Path $PSScriptRoot 'tunnel.dex')
