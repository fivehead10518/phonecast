# Baut Phonecast: Native-DLL, Starter, App-Fenster, Setup.exe und das ZIP in ..\publish.
# Benoetigt nur Windows (C#-Compiler von .NET Framework 4.x ist enthalten), keinen Download.
#   powershell -ExecutionPolicy Bypass -File build.ps1
$ErrorActionPreference = 'Stop'
$version = '2.3.1'
$appId   = 'Phonecast'
$src     = $PSScriptRoot
$publish = Join-Path (Split-Path -Parent $src) 'publish'          # Ziel: nur das ZIP zum Verteilen
$stage   = Join-Path ([IO.Path]::GetTempPath()) "$appId-build"     # Zwischenordner, wird am Ende geloescht
$release = Join-Path $stage "$appId-$version"
$zip     = Join-Path $publish "$appId-$version.zip"
$csc     = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$icon    = Join-Path $src 'app\icon.ico'
$mani    = Join-Path $src 'shared\app.manifest'

function Invoke-Csc { & $csc /nologo /codepage:65001 /optimize+ /warn:4 @args; if ($LASTEXITCODE) { throw "csc fehlgeschlagen ($LASTEXITCODE)" } }

if (Test-Path $stage) { Remove-Item $stage -Recurse -Force }
New-Item -ItemType Directory -Force $publish | Out-Null
$appOut = Join-Path $release 'app'
New-Item -ItemType Directory -Force $appOut | Out-Null

# 1. Gemeinsamer Kern als DLL (fuer das App-Skript)
Invoke-Csc /target:library "/out:$appOut\$appId.Native.dll" (Join-Path $src 'shared\Native.cs')
# 2. Starter (ohne Konsole, mit Manifest und Symbol; mit Platzhalterfenster, nutzt den gemeinsamen Kern)
Invoke-Csc /target:winexe "/win32icon:$icon" "/win32manifest:$mani" /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:System.Core.dll `
    "/out:$appOut\$appId.exe" (Join-Path $src 'app\Launcher.cs') (Join-Path $src 'shared\Native.cs')
# 3. Installer (Setup.cs + gemeinsamer Kern in einer Datei)
Invoke-Csc /target:winexe "/win32icon:$icon" "/win32manifest:$mani" /r:System.Management.dll /r:System.Core.dll `
    "/out:$release\Setup.exe" (Join-Path $src 'installer\Setup.cs') (Join-Path $src 'shared\Native.cs')

# 3b. App-Fenster (WPF): eigenes Programm im Unterordner apps, mit eigenem scrcpy 5.1. Dessen Server bekommt einen
#     zusaetzlichen Android-Schalter, damit die Handy-App am PC dem Handy weder Fokus noch Bildschirmtastatur wegnimmt.
$phone = Join-Path $src 'apps'; $phoneOut = Join-Path $appOut 'apps'
New-Item -ItemType Directory -Force (Join-Path $phoneOut 'scrcpy') | Out-Null
$fw = Split-Path $csc; $wpf = Join-Path $fw 'WPF'; $meta = Join-Path $env:WINDIR 'System32\WinMetadata'      # Windows-Benachrichtigungen
Invoke-Csc /target:winexe "/win32icon:$icon" "/win32manifest:$mani" "/r:$wpf\PresentationCore.dll" "/r:$wpf\PresentationFramework.dll" "/r:$wpf\WindowsBase.dll" `
    "/r:$wpf\UIAutomationClient.dll" "/r:$wpf\UIAutomationTypes.dll" "/r:$fw\System.Xaml.dll" /r:System.Core.dll /r:System.Windows.Forms.dll /r:System.Drawing.dll `
    "/r:$fw\System.Runtime.dll" "/r:$fw\System.Runtime.InteropServices.WindowsRuntime.dll" "/r:$fw\System.Runtime.WindowsRuntime.dll" "/r:$meta\Windows.Foundation.winmd" "/r:$meta\Windows.Data.winmd" "/r:$meta\Windows.UI.winmd" `
    "/out:$phoneOut\PhonecastApps.exe" /r:System.Security.dll (Get-ChildItem $phone -Filter *.cs | ForEach-Object FullName) (Join-Path $src 'shared\tunnel\Tunnel.cs')
Copy-Item (Join-Path $phone 'icons.dex'), (Join-Path $phone 'seite.dex'), (Join-Path $src 'shared\tunnel\tunnel.dex') $phoneOut
Copy-Item (Join-Path $src 'third_party\scrcpy-5.1\*') (Join-Path $phoneOut 'scrcpy') -Exclude 'scrcpy-server'
Copy-Item (Join-Path $src 'third_party\scrcpy\adb*'), (Join-Path $src 'third_party\scrcpy\AdbWin*') (Join-Path $phoneOut 'scrcpy')      # adb: dieselbe Datei wie fuer das Hauptfenster
& "$env:WINDIR\System32\WindowsPowerShell\v1.0\powershell.exe" -NoProfile -ExecutionPolicy Bypass -File (Join-Path $phone 'server-anpassen.ps1') `
    -Quelle (Join-Path $src 'third_party\scrcpy-5.1\scrcpy-server') -Ziel (Join-Path $phoneOut 'scrcpy\scrcpy-server')
if ($LASTEXITCODE) { throw "scrcpy-server konnte nicht angepasst werden ($LASTEXITCODE)" }

# 4. App-Skript als UTF-8 mit BOM (Windows PowerShell 5.1 braucht das fuer Umlaute)
$ps1 = Get-Content (Join-Path $src "app\$appId.ps1") -Raw -Encoding UTF8
[IO.File]::WriteAllText((Join-Path $appOut "$appId.ps1"), $ps1, (New-Object Text.UTF8Encoding($true)))
# Syntaxpruefung mit Windows PowerShell 5.1 (so laeuft das Skript beim Nutzer)
$check = "`$e=`$null; [void][System.Management.Automation.Language.Parser]::ParseFile('$appOut\$appId.ps1',[ref]`$null,[ref]`$e); " +
         "`$e | ForEach-Object { 'Z.' + `$_.Extent.StartLineNumber + ': ' + `$_.Message }"
$errs = & "$env:WINDIR\System32\WindowsPowerShell\v1.0\powershell.exe" -NoProfile -Command $check
if ($errs) { throw "Syntaxfehler in $appId.ps1 (PowerShell 5.1):`n$($errs -join "`n")" }
Copy-Item $icon $appOut
Copy-Item (Join-Path $src 'third_party\scrcpy\*') $appOut
# ARM64-Ausgabe der scrcpy-Dateien, die sich unterscheiden: Setup.exe installiert sie auf Windows on ARM statt der x64-Dateien
New-Item -ItemType Directory -Force (Join-Path $appOut 'arm64') | Out-Null
Copy-Item (Join-Path $src 'third_party\scrcpy-arm64\*') (Join-Path $appOut 'arm64')
Set-Content (Join-Path $appOut 'VERSION.txt') $version -Encoding ASCII

# 5. Dokumentation
Copy-Item (Join-Path $src 'README.md'),(Join-Path $src 'THIRD-PARTY-NOTICES.txt'), (Join-Path $src 'LICENSE') $release
Copy-Item (Join-Path $src 'docs') $release -Recurse          # Bilder fuer README.md

# 6. Pruefung: keine persoenlichen Daten im Paket
$pattern = '\b(?:10|172\.(?:1[6-9]|2\d|3[01])|192\.168)\.\d{1,3}\.\d{1,3}\b|C:\\Users\\|\\Users\\[^\\]+\\|@[a-z0-9-]+\.[a-z]{2,}'
$hits = Get-ChildItem $release -Recurse -File -Include *.ps1, *.cs, *.md, *.txt, *.json, *.manifest |
    Select-String -Pattern $pattern -AllMatches
if ($hits) { $hits | ForEach-Object { Write-Warning "Moegliche persoenliche Daten: $($_.Path):$($_.LineNumber): $($_.Line.Trim())" } }

# 7. ZIP
if (Test-Path $zip) { Remove-Item $zip -Force }
Add-Type -AssemblyName System.IO.Compression.FileSystem
[IO.Compression.ZipFile]::CreateFromDirectory($release, $zip, 'Optimal', $true)
Remove-Item $stage -Recurse -Force
"ZIP: $zip"
