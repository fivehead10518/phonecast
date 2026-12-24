# Baut seite.dex aus Seite.java. Nur noetig, wenn sich Seite.java aendert; die fertige Datei liegt im Projekt.
# Braucht ein JDK und die Android Build-Tools: seite-bauen.ps1 -Jdk <Ordner> -BuildTools <Ordner>
param([Parameter(Mandatory)][string]$Jdk, [Parameter(Mandatory)][string]$BuildTools)
$ErrorActionPreference = 'Stop'
$out = Join-Path ([IO.Path]::GetTempPath()) 'seite-bau'; if (Test-Path $out) { Remove-Item $out -Recurse -Force }
# Platzhalter fuer Klassen, die am Handy schon da sind (nur zum Uebersetzen, nicht in der fertigen Datei)
$stubs = @{
    'android\os\IBinder' = 'package android.os; public interface IBinder {}'
    'android\os\IInterface' = 'package android.os; public interface IInterface { IBinder asBinder(); }'
    'android\os\Binder' = 'package android.os; public class Binder implements IBinder {}'
    'android\os\Bundle' = 'package android.os; public class Bundle { public Object get(String k) { return null; } }'
    'android\graphics\Bitmap' = 'package android.graphics; public class Bitmap {}'
    'android\app\IAssistDataReceiver' = 'package android.app; public interface IAssistDataReceiver extends android.os.IInterface { void onHandleAssistData(android.os.Bundle b); void onHandleAssistScreenshot(android.graphics.Bitmap b); abstract class Stub extends android.os.Binder implements IAssistDataReceiver { public android.os.IBinder asBinder() { return this; } } }'
}
foreach ($k in $stubs.Keys) { $f = "$out\stubs\$k.java"; New-Item -ItemType Directory -Force (Split-Path $f) | Out-Null; [IO.File]::WriteAllText($f, $stubs[$k]) }
& "$Jdk\bin\javac.exe" --release 11 -encoding UTF-8 -sourcepath "$out\stubs" -d $out (Join-Path $PSScriptRoot 'Seite.java'); if ($LASTEXITCODE) { throw 'javac' }
& "$Jdk\bin\java.exe" -cp "$BuildTools\lib\d8.jar" com.android.tools.r8.D8 --release --min-api 30 --lib $Jdk --output $out (Get-ChildItem $out -Filter 'Seite*.class' | ForEach-Object FullName); if ($LASTEXITCODE) { throw 'd8' }
Copy-Item "$out\classes.dex" (Join-Path $PSScriptRoot 'seite.dex') -Force; Remove-Item $out -Recurse -Force
Get-Item (Join-Path $PSScriptRoot 'seite.dex')
