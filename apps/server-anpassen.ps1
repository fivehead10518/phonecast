# Ergaenzt im scrcpy-Server (Apache 2.0, v5.1) den Android-Schalter VIRTUAL_DISPLAY_FLAG_STEAL_TOP_FOCUS_DISABLED (1 << 16):
# Das PC-Fenster nimmt dem Handy dann weder Eingabefokus noch Bildschirmtastatur weg.
# Geaendert wird genau ein Wert: die zusammengefassten Schalter fuer Android 14+ (0xFC00) -> 0x1FC00. Mehrfaches Ausfuehren schadet nicht.
param([Parameter(Mandatory)][string]$Quelle, [Parameter(Mandatory)][string]$Ziel)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.IO.Compression, System.IO.Compression.FileSystem
Add-Type @"
public static class DexPatch {
  public static int[] Find(byte[] b, byte hi) { var l = new System.Collections.Generic.List<int>(); for (int i = 0x70; i + 6 <= b.Length; i += 2) if (b[i] == 0x14 && b[i+2] == 0 && b[i+3] == 0xFC && b[i+4] == hi && b[i+5] == 0) l.Add(i); return l.ToArray(); }
  public static void Seal(byte[] b) { using (var h = System.Security.Cryptography.SHA1.Create()) { var d = h.ComputeHash(b, 32, b.Length - 32); System.Array.Copy(d, 0, b, 12, 20); }
    uint x = 1, y = 0; for (int i = 12; i < b.Length; i++) { x = (x + b[i]) % 65521; y = (y + x) % 65521; } System.Array.Copy(System.BitConverter.GetBytes((y << 16) | x), 0, b, 8, 4); }
}
"@
$tmp = "$Ziel.neu"; Copy-Item $Quelle $tmp -Force
$zip = [IO.Compression.ZipFile]::Open($tmp, 'Update')
try {
  $e = $zip.GetEntry('classes.dex'); $m = New-Object IO.MemoryStream; $s = $e.Open(); $s.CopyTo($m); $s.Dispose(); $b = $m.ToArray()
  $alt = [DexPatch]::Find($b, 0); $neu = [DexPatch]::Find($b, 1)
  if ($alt.Count -eq 0 -and $neu.Count -eq 1) { 'schon ergaenzt' }
  elseif ($alt.Count -eq 1) {
    $b[$alt[0] + 4] = 1; [DexPatch]::Seal($b); $e.Delete()
    $n = $zip.CreateEntry('classes.dex'); $o = $n.Open(); $o.Write($b, 0, $b.Length); $o.Dispose(); "ergaenzt an Stelle $($alt[0])"
  } else { throw "Wert nicht eindeutig gefunden: $($alt.Count) Treffer" }
} finally { $zip.Dispose() }
Move-Item $tmp $Ziel -Force
