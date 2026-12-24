# Phonecast
# Startet scrcpy ohne Konsole, findet das Android-Gerät selbst (USB, WLAN, neue IP) und öffnet ein
# Fenster in fester Größe ohne schwarze Ränder, mittig im rechten Drittel des Hauptbildschirms.
#
# Gerätesuche:
#   - Erster Start: alle erreichbaren Geräte (USB, bestehende WLAN-Verbindungen, Kabelloses Debugging,
#     Heimnetz) einsammeln; bei mehreren fragt ein Aufgabendialog. Das Gerät wird gemerkt (Seriennummer).
#   - Danach: bestehende Verbindung -> zuletzt bekannte IP -> letzte Adresse von Kabellosem Debugging
#     -> USB (WLAN-Modus einschalten) -> Kabelloses Debugging (mDNS) -> neue IP im Heimnetz
#     -> Portsuche für Kabelloses Debugging auf der letzten IP (Android wählt den Port zufällig).
#   - Ohne Kabel: Gerät mit Kopplungscode koppeln (Kabelloses Debugging, Android 11+), Knopf im Hinweis
#     „Kein Android-Gerät gefunden“.
# Einstellungen: %APPDATA%\Phonecast\device.json  (löschen = anderes Gerät verwenden)
# Dialoge: Windows-Aufgabendialog aus Phonecast.Native.dll (gemeinsamer Kern, siehe source\shared).
# Start-Protokoll (Dauer jedes Schritts): %APPDATA%\Phonecast\startup.log
# Parameter (vom Starter): -T0 = Zeitpunkt des Klicks (UTC-Ticks), -Placeholder = Fenster des Platzhalters

# -Pair (Menü im Infobereich, "Neues Gerät koppeln"): nur koppeln und das Gerät merken, ohne Bild; Rückgabe 0 = neues Gerät gemerkt

param([long]$T0 = 0, [long]$Placeholder = 0, [switch]$Pair)
$ErrorActionPreference = 'Continue'
$dir      = Split-Path -Parent $MyInvocation.MyCommand.Path
$adb      = Join-Path $dir 'adb.exe'
$env:ADB_BURST_MODE = '1'      # falls dieses Fenster den adb-Server startet: Schnellmodus (siehe Tunnel.cs)
$appId    = 'Phonecast'      # gleiche ID wie die Startmenü-Verknüpfung -> ein Taskleisten-Symbol
$appName  = 'Phonecast'
$launcher = Join-Path $dir 'Phonecast.exe'
$dataDir  = Join-Path $env:APPDATA $appId
$cfgFile  = Join-Path $dataDir 'device.json'
$port     = 5555

Add-Type -Path (Join-Path $dir 'Phonecast.Native.dll')
[WinNative.TaskDialog]::IconSource = $launcher
[WinNative.VisualStyles]::ManifestSource = $launcher
function T([string]$de, [string]$en) { [WinNative.Lang]::T($de, $en) }

# In echten Bildschirmpixeln rechnen (wie scrcpy), sonst stimmen Position und Dialoge bei Skalierung nicht
[WinNative.Win]::SetThreadDpiAwarenessContext([IntPtr](-4)) | Out-Null   # PER_MONITOR_AWARE_V2

# ---------------------------------------------------------------- Nur einmal starten
$mutex = New-Object System.Threading.Mutex($false, "Local\$appId")
$first = $true
if (-not $Pair) { try { $first = $mutex.WaitOne(0) } catch { $first = $true } }   # verwaister Mutex nach Absturz = frei; Koppeln geht auch neben einem offenen Bild
if (-not $first) {
    # Läuft schon: vorhandenes Fenster nach vorne holen
    $own = Get-CimInstance Win32_Process -Filter "Name='scrcpy.exe'" |
        Where-Object { $_.ExecutablePath -and $_.ExecutablePath.StartsWith($dir + '\', 'OrdinalIgnoreCase') }
    foreach ($o in $own) {
        $h = [WinNative.Win]::FindWindowOfProcess([int]$o.ProcessId, 'SDL_app')
        if ($h -ne [IntPtr]::Zero) { [WinNative.Win]::BringToFront($h); break }
    }
    exit
}

# ---------------------------------------------------------------- Start-Protokoll
New-Item -ItemType Directory -Force $dataDir | Out-Null
$logFile = Join-Path $dataDir 'startup.log'
$clickUtc = if ($T0 -gt 0) { New-Object DateTime $T0, ([DateTimeKind]::Utc) } else { [DateTime]::UtcNow }
if ((Test-Path $logFile) -and (Get-Item $logFile).Length -gt 64KB) {
    Set-Content $logFile (Get-Content $logFile | Select-Object -Last 300) -Encoding UTF8   # nur die letzten Starts behalten
}
function Write-StartLog([string]$msg) {
    $ms = ([DateTime]::UtcNow - $clickUtc).TotalMilliseconds
    Add-Content $logFile ('{0:yyyy-MM-dd HH:mm:ss}  +{1,6:0} ms  {2}' -f [DateTime]::Now, $ms, $msg) -Encoding UTF8
}
Write-StartLog ('--- Start' + $(if ($Placeholder) { ' (mit Platzhalter)' } else { '' }))

# Platzhalter des Starters (Fenster an der Stelle des kommenden Bildes). Schließt der Nutzer ihn, wird abgebrochen.
function Close-Placeholder {
    if ($script:Placeholder) { [WinNative.Win]::PostMessage([IntPtr]$script:Placeholder, 0x0010, [IntPtr]::Zero, [IntPtr]::Zero) | Out-Null; $script:Placeholder = 0 }
}
function Test-PlaceholderClosedByUser { return ($script:Placeholder -and -not [WinNative.Win]::IsWindow([IntPtr]$script:Placeholder)) }

# ---------------------------------------------------------------- Einstellungen
# serial = gemerktes Gerät, ip = letzte IP, addr = letzte Adresse (ip:port) von Kabellosem Debugging,
# model = Gerätename, win = Lage des Bildes (x,y,b,h) + Arbeitsbereich/DPI dazu (für den Platzhalter)
function Read-Config {
    $c = $null
    if (Test-Path $cfgFile) { try { $c = Get-Content $cfgFile -Raw | ConvertFrom-Json } catch { } }
    if (-not $c) { $c = New-Object psobject }
    foreach ($n in 'serial', 'ip', 'addr', 'model', 'win') {
        if ($c.PSObject.Properties.Name -notcontains $n) { $c | Add-Member -NotePropertyName $n -NotePropertyValue $null }
    }
    return $c
}
function Save-Config {
    New-Item -ItemType Directory -Force $dataDir | Out-Null
    [pscustomobject]@{ serial = $cfg.serial; ip = $cfg.ip; addr = $cfg.addr; model = $cfg.model; win = $cfg.win } |
        ConvertTo-Json | Set-Content $cfgFile -Encoding UTF8
}
$cfg = Read-Config

# ---------------------------------------------------------------- adb-Hilfsfunktionen
function Invoke-Adb { & $adb @args 2>&1 | ForEach-Object { "$_" } }

function Get-DeviceSerial([string]$target) {
    $s = Invoke-Adb -s $target shell getprop ro.serialno | Select-Object -First 1
    if ($s) { return $s.Trim() } else { return $null }
}

# Passt das Gerät hinter $target? (Ohne gemerkte Seriennummer passt jedes Gerät.)
function Test-Device([string]$target) {
    $s = Get-DeviceSerial $target
    if (-not $s -or $s -match 'error|not found|offline|unauthorized') { return $null }
    if ($cfg.serial -and $s -ne $cfg.serial) { return $null }
    return $s
}

function Get-DeviceModel([string]$target) {
    $m = Invoke-Adb -s $target shell getprop ro.product.model | Select-Object -First 1
    if ($m) { return $m.Trim() } else { return $target }
}

function Test-Port([string]$target, [int]$timeoutMs = 700) {
    # Schnelltest, ob ip:port antwortet (adb connect wartet sonst bis zu 20 s)
    $ip, $p = $target -split ':'
    $c = New-Object System.Net.Sockets.TcpClient
    try { $t = $c.ConnectAsync($ip, [int]$p); return ($t.Wait($timeoutMs) -and $c.Connected) }
    catch { return $false } finally { $c.Close() }
}

function Connect-Device([string]$target) {
    if (-not (Test-Port $target)) { return $null }
    $out = (Invoke-Adb connect $target) -join ' '
    if ($out -match 'connected to') {
        Start-Sleep -Milliseconds 300
        $s = Test-Device $target
        if ($s) { return $s }
    }
    # Nur Verbindungen trennen, die wir selbst gerade aufgebaut haben (andere Programme nicht stören)
    if ($out -notmatch 'already connected') { Invoke-Adb disconnect $target | Out-Null }
    return $null
}

function Get-AdbDevices {
    # Port 5555 uebers Netz waere unverschluesselt: nicht benutzen. 127.0.0.1 ist der verschluesselte Tunnel von PhonecastApps.
    Invoke-Adb devices | Where-Object { $_ -match '^(\S+)\s+device$' -and ($Matches[1] -match '^127\.0\.0\.1:' -or $Matches[1] -notmatch ':5555$') } | ForEach-Object {
        $null = $_ -match '^(\S+)\s+device$'
        [pscustomobject]@{ Id = $Matches[1]; Network = ($Matches[1] -match ':\d+$') }
    }
}

# Adressen von Geräten im Netz: Kabelloses Debugging (mDNS)
function Get-NetworkTargets {
    $targets = New-Object System.Collections.Generic.List[string]
    foreach ($line in (Invoke-Adb mdns services | Where-Object { $_ -match '_adb-tls-connect' })) {
        # Gerät schon gewählt: nur dessen Eintrag (Name "adb-<Seriennummer>-…"). Sonst verband sich die Suche kurz
        # mit fremden Geräten (z. B. dem Tablet eines anderen Programms) und trennte sie wieder - das konnte genau dann
        # deren Verbindung stören, wenn beide gleichzeitig suchen (nach dem Standby).
        if ($cfg.serial -and $line -match '^\s*adb-(\S+)-[^-\s]+\s' -and $Matches[1] -ne $cfg.serial) { continue }
        if ($line -match '(\d+\.\d+\.\d+\.\d+:\d+)') { $targets.Add($Matches[1]) }
    }
    return $targets
}

function Test-Reachable([string]$ip) {
    # Ping wirft eine Ausnahme statt „nicht erreichbar“, wenn der PC selbst kein Netz hat
    try { if ((New-Object System.Net.NetworkInformation.Ping).Send($ip, 800).Status -eq 'Success') { return $true } } catch { }
    # Android beantwortet Pings im Stromsparen oft nicht (gemessen: 1 von 15), die Frage nach der Hardware-Adresse schon
    return [WinNative.Win]::AnswersArp($ip)
}

# Kabelloses Debugging: Android wählt den Port nach jedem Einschalten von WLAN/Debugging zufällig (30000-50000),
# mDNS meldet ihn nicht zuverlässig. Alle Ports der IP in Blöcken prüfen (wie Mouse Bridge for Android, dort
# gemessen ~3-13 s) und mit dem ersten offenen Port verbinden, hinter dem das (gemerkte) Gerät antwortet.
function Find-WirelessDebugging([string]$ip) {
    if (-not $ip) { return $null }
    if (-not (Test-Port "${ip}:$port" 300) -and -not (Test-Reachable $ip)) { return $null }   # Gerät aus / schläft
    for ($start = 30000; $start -lt 50000; $start += 2500) {
        $probes = foreach ($p in $start..($start + 2499)) {
            $c = [System.Net.Sockets.TcpClient]::new()
            $t = $null; try { $t = $c.ConnectAsync($ip, $p) } catch { }
            [pscustomobject]@{ Port = $p; Client = $c; Task = $t }
        }
        Start-Sleep -Milliseconds 600
        $open = @($probes | Where-Object { $_.Task -and $_.Task.Status -eq 'RanToCompletion' } | ForEach-Object { $_.Port })
        $probes | ForEach-Object { $_.Client.Close() }
        foreach ($p in $open) { if (-not [WinNative.Win]::SpeaksAdb($ip, $p)) { continue }; $s = Connect-Device "${ip}:$p"; if ($s) { return @("${ip}:$p", $s) } }
    }
    return $null
}

# ---------------------------------------------------------------- Koppeln mit Kopplungscode (ohne Kabel)
# Standard-Windows-Steuerelemente (WinForms) - der Aufgabendialog hat keine Eingabefelder. adb läuft dabei im
# Hintergrund, damit das Fenster nie hängt. Rückgabe: IP des gekoppelten Geräts oder $null.
function Start-AdbAsync([string]$arguments) {
    $psi = New-Object System.Diagnostics.ProcessStartInfo $adb, $arguments
    $psi.UseShellExecute = $false; $psi.CreateNoWindow = $true
    $psi.RedirectStandardOutput = $true; $psi.RedirectStandardError = $true
    $p = [System.Diagnostics.Process]::Start($psi)
    return [pscustomobject]@{ Process = $p; Out = $p.StandardOutput.ReadToEndAsync(); Err = $p.StandardError.ReadToEndAsync(); Started = [DateTime]::Now }
}
function Get-AdbAsyncResult($job) {
    if (-not $job.Process.HasExited) { return $null }
    return ($job.Out.Result + $job.Err.Result)
}

function Show-Pairing {
    Add-Type -AssemblyName System.Windows.Forms, System.Drawing
    [System.Windows.Forms.Application]::EnableVisualStyles()
    # WinForms skaliert mit der System-DPI (wie Mouse Bridge for Android); danach zurück auf Per-Monitor
    [WinNative.Win]::SetThreadDpiAwarenessContext([IntPtr](-2)) | Out-Null
    Invoke-Adb start-server | Out-Null

    $f = New-Object System.Windows.Forms.Form
    $f.SuspendLayout()
    $f.Text = (T 'Gerät koppeln - ' 'Pair device - ') + $appName
    $f.FormBorderStyle = 'FixedDialog'; $f.MaximizeBox = $false; $f.MinimizeBox = $false
    $f.StartPosition = 'CenterScreen'; $f.ClientSize = New-Object System.Drawing.Size(560, 300)
    $f.Font = [System.Drawing.SystemFonts]::MessageBoxFont                  # Windows-Dialogschrift (Segoe UI)
    try { $f.Icon = New-Object System.Drawing.Icon (Join-Path $dir 'icon.ico') } catch { }
    $intro = New-Object System.Windows.Forms.Label
    $intro.SetBounds(16, 12, 528, 140)
    $nl = "`r`n"
    $intro.Text = T ('So verbinden Sie Ihr Android-Gerät ohne Kabel (einmalig, Android 11 oder neuer):' + $nl +
                     '1.  Gerät und PC im selben WLAN.' + $nl +
                     '2.  Am Gerät Entwickleroptionen einschalten: Einstellungen > „Über das Telefon“ bzw. „Über das Tablet“ > 7-mal auf „Build-Nummer“ tippen.' + $nl +
                     '3.  Einstellungen > System > Entwickleroptionen > „Debugging über WLAN“ einschalten.' + $nl +
                     '4.  Dort „Gerät über Kopplungscode koppeln“ antippen. Das Gerät zeigt einen 6-stelligen Code.' + $nl +
                     '5.  Code unten eingeben und „Koppeln“ klicken.') `
                    ('How to connect your Android device without a cable (one time only, Android 11 or later):' + $nl +
                     '1.  Device and PC on the same Wi-Fi network.' + $nl +
                     '2.  Turn on developer options on the device: Settings > "About phone" or "About tablet" > tap "Build number" 7 times.' + $nl +
                     '3.  Settings > System > Developer options > turn on "Wireless debugging".' + $nl +
                     '4.  There, tap "Pair device with pairing code". The device shows a 6-digit code.' + $nl +
                     '5.  Enter the code below and click "Pair".')
    $g = New-Object System.Windows.Forms.GroupBox
    $g.Text = T 'Koppeln (WLAN)' 'Pair (Wi-Fi)'; $g.SetBounds(12, 156, 536, 100)
    $lAddr = New-Object System.Windows.Forms.Label; $lAddr.Text = T 'Kopplungsadresse:' 'Pairing address:'; $lAddr.SetBounds(12, 28, 120, 20)
    $tAddr = New-Object System.Windows.Forms.TextBox; $tAddr.SetBounds(136, 25, 180, 23)
    $lCode = New-Object System.Windows.Forms.Label; $lCode.Text = 'Code:'; $lCode.SetBounds(330, 28, 42, 20)
    $tCode = New-Object System.Windows.Forms.TextBox; $tCode.SetBounds(374, 25, 70, 23); $tCode.MaxLength = 6
    $bPair = New-Object System.Windows.Forms.Button; $bPair.Text = T 'Koppeln' 'Pair'; $bPair.SetBounds(452, 23, 72, 25)
    $lStat = New-Object System.Windows.Forms.Label; $lStat.SetBounds(12, 58, 512, 36)
    $lStat.Text = T 'Suche Gerät im Kopplungsmodus …' 'Looking for a device in pairing mode …'
    $g.Controls.AddRange(@($lAddr, $tAddr, $lCode, $tCode, $bPair, $lStat))
    $bClose = New-Object System.Windows.Forms.Button; $bClose.Text = T 'Schließen' 'Close'; $bClose.SetBounds(436, 264, 112, 25)
    $bClose.DialogResult = 'Cancel'
    $f.Controls.AddRange(@($intro, $g, $bClose)); $f.CancelButton = $bClose; $f.AcceptButton = $bPair
    # Maße gelten für 100 %; bei höherer Skalierung vergrößert WinForms Fenster und Steuerelemente passend
    $f.AutoScaleDimensions = New-Object System.Drawing.SizeF(96, 96); $f.AutoScaleMode = 'Dpi'; $f.ResumeLayout($false)

    $state = @{ AddrTyped = $false; Mdns = $null; Pair = $null; PairedIp = $null }
    $tAddr.Add_KeyPress({ $state.AddrTyped = $true })
    $timer = New-Object System.Windows.Forms.Timer; $timer.Interval = 500
    $timer.Add_Tick({
        # Kopplungsadresse automatisch aus mDNS (_adb-tls-pairing) übernehmen
        if ($state.Mdns) {
            $r = Get-AdbAsyncResult $state.Mdns
            if ($null -ne $r) {
                $state.Mdns = $null
                $pairLine = ($r -split "`n") | Where-Object { $_ -match '_adb-tls-pairing' -and $_ -match '(\d+\.\d+\.\d+\.\d+:\d+)' } | Select-Object -First 1
                if ($pairLine -and $pairLine -match '(\d+\.\d+\.\d+\.\d+:\d+)') {
                    if (-not $state.AddrTyped -and $tAddr.Text -ne $Matches[1]) { $tAddr.Text = $Matches[1] }
                    if (-not $state.Pair) { $lStat.Text = T 'Gerät im Kopplungsmodus gefunden – Code eingeben und „Koppeln“ klicken.' 'Device in pairing mode found – enter the code and click "Pair".' }
                } elseif (-not $state.Pair) {
                    $lStat.Text = T 'Kein Gerät im Kopplungsmodus gefunden (Schritt 4) – oder die Adresse vom Gerät von Hand eingeben.' 'No device in pairing mode found (step 4) – or enter the address shown on the device.'
                }
            } elseif (([DateTime]::Now - $state.Mdns.Started).TotalSeconds -gt 8) { try { $state.Mdns.Process.Kill() } catch { }; $state.Mdns = $null }
        } elseif (-not $state.Pair -and ([DateTime]::Now.Second % 2) -eq 0) {
            $state.Mdns = Start-AdbAsync 'mdns services'
        }
        # Ergebnis von „adb pair“
        if ($state.Pair) {
            $r = Get-AdbAsyncResult $state.Pair
            if ($null -eq $r -and ([DateTime]::Now - $state.Pair.Started).TotalSeconds -gt 25) { try { $state.Pair.Process.Kill() } catch { }; $r = '' }
            if ($null -ne $r) {
                $state.Pair = $null; $bPair.Enabled = $true; $tCode.Text = ''
                if ($r -match 'Successfully paired') {
                    $state.PairedIp = ($tAddr.Text.Trim() -split ':')[0]
                    $f.DialogResult = 'OK'; $f.Close()
                } else {
                    $msg = $r.Trim(); if (-not $msg) { $msg = T 'keine Antwort' 'no response' }
                    $lStat.Text = (T 'Koppeln fehlgeschlagen: ' 'Pairing failed: ') + $msg + (T ' – Code abgelaufen? Neuen Code am Gerät anzeigen lassen.' ' – code expired? Show a new code on the device.')
                }
            }
        }
    })
    $bPair.Add_Click({
        $a = $tAddr.Text.Trim(); $c = $tCode.Text.Trim()
        if ($a -notmatch '^\d+\.\d+\.\d+\.\d+:\d+$' -or $c -notmatch '^\d{6}$') {
            $lStat.Text = T 'Bitte die Kopplungsadresse (IP-Adresse:Port, wie am Gerät angezeigt) und den 6-stelligen Code eingeben.' 'Please enter the pairing address (IP address:port, as shown on the device) and the 6-digit code.'
            return
        }
        $bPair.Enabled = $false; $lStat.Text = T 'Kopple …' 'Pairing …'
        $state.Pair = Start-AdbAsync "pair $a $c"
    })
    $f.Add_Shown({ $state.Mdns = Start-AdbAsync 'mdns services'; $timer.Start(); $f.Activate() })
    [void]$f.ShowDialog()
    $timer.Stop(); $timer.Dispose(); $f.Dispose()
    [WinNative.Win]::SetThreadDpiAwarenessContext([IntPtr](-4)) | Out-Null
    return $state.PairedIp
}

# Auswahl per Aufgabendialog, wenn beim ersten Start mehrere Geräte erreichbar sind
function Select-Device($list) {
    $page = New-Object WinNative.TaskDialogPage
    $page.Title = $appName
    $page.Icon = [WinNative.TaskDialogIcon]::App
    $page.Instruction = T 'Welches Gerät soll gespiegelt werden?' 'Which device do you want to mirror?'
    $page.Content = T 'Ihre Auswahl wird gemerkt. Ein anderes Gerät können Sie später über das Telefon-Symbol im Infobereich koppeln.' `
                      'Your choice will be remembered. To use a different device later, pair it from the phone icon in the notification area.'
    for ($i = 0; $i -lt $list.Count; $i++) {
        $kind = if ($list[$i].Network) { T 'WLAN' 'Wi-Fi' } else { 'USB' }
        $page.RadioButtons.Add([WinNative.TaskDialogButton]::new(1000 + $i, "$($list[$i].Model)  ($kind)"))
    }
    $page.CommonButtons = [WinNative.TaskDialogButtons]::OK -bor [WinNative.TaskDialogButtons]::Cancel
    $r = [WinNative.TaskDialog]::Show($page)
    if ($r -ne [WinNative.TaskDialogButtons]::IdOK) { return $null }
    return $list[$page.SelectedRadio - 1000]
}

function Find-Device {
    Invoke-Adb start-server | Out-Null

    # Bereits verbundene Geräte (WLAN und USB); mit gemerkter Seriennummer nur dieses Gerät. Die zuletzt
    # benutzte Adresse zuerst prüfen und dann aufhören - andere verbundene Geräte kosten sonst je eine Abfrage.
    $devs = @(Get-AdbDevices)
    Write-StartLog "adb: $($devs.Count) Verbindung(en)"
    if ($cfg.serial) { $devs = @($devs | Sort-Object { -not ($_.Id -eq $cfg.addr -or $_.Id -eq "$($cfg.ip):$port") }) }
    $connected = @()
    foreach ($d in $devs) {
        $s = Test-Device $d.Id
        if (-not $s) { continue }
        $m = if ($cfg.serial) { $null } else { Get-DeviceModel $d.Id }      # Name nur für die Auswahl beim ersten Start
        $connected += [pscustomobject]@{ Id = $d.Id; Network = $d.Network; Serial = $s; Model = $m; Ours = $false }
        if ($cfg.serial -and $d.Network) { break }
    }

    if (-not $cfg.serial) {
        # Erster Start: alle erreichbaren Geräte einsammeln und bei mehreren fragen
        $all = New-Object System.Collections.ArrayList; $connected | ForEach-Object { [void]$all.Add($_) }
        foreach ($t in (Get-NetworkTargets)) {
            if ($all | Where-Object { $_.Id -eq $t }) { continue }
            $s = Connect-Device $t
            if ($s) { [void]$all.Add([pscustomobject]@{ Id = $t; Network = $true; Serial = $s; Model = (Get-DeviceModel $t); Ours = $true }) }
        }
        # Gerade gekoppelt (IP bekannt), aber per mDNS nicht gefunden: Port von Kabellosem Debugging suchen
        if ($all.Count -eq 0 -and $cfg.ip) {
            $w = Find-WirelessDebugging $cfg.ip
            if ($w) { [void]$all.Add([pscustomobject]@{ Id = $w[0]; Network = $true; Serial = $w[1]; Model = (Get-DeviceModel $w[0]); Ours = $true }) }
        }
        if ($all.Count -eq 0) { return $null }
        $unique = @($all | Sort-Object { -not $_.Network } | Group-Object Serial | ForEach-Object { $_.Group[0] })
        # Immer bestätigen lassen (auch bei nur einem Gerät): es könnte z. B. das Gerät eines anderen Programms sein
        $script:busy.Stop(); $chosen = Select-Device $unique
        # Selbst aufgebaute Verbindungen zu nicht gewählten Geräten wieder trennen
        $all | Where-Object { $_.Ours -and (-not $chosen -or $_.Serial -ne $chosen.Serial) } | ForEach-Object { Invoke-Adb disconnect $_.Id | Out-Null }
        if (-not $chosen) { exit }
        $cfg.serial = $chosen.Serial
        $connected = @($all | Where-Object { $_.Serial -eq $chosen.Serial })
    }

    # 1. Per WLAN verbunden?
    $net = $connected | Where-Object Network | Select-Object -First 1
    if ($net) { Write-StartLog 'Gerät: bestehende WLAN-Verbindung'; return @($net.Id, $net.Serial) }

    # 3. Letzte Adresse von Kabellosem Debugging (gilt, bis WLAN oder Debugging am Gerät neu eingeschaltet wird)
    if ($cfg.addr) {
        $s = Connect-Device $cfg.addr; if ($s) { Write-StartLog 'Gerät: letzte Adresse von Debugging über WLAN'; return @($cfg.addr, $s) }
        Write-StartLog 'letzte Adresse von Debugging über WLAN: nicht erreichbar'
    }

    # 4. Per USB angeschlossen?
    $usb = $connected | Where-Object { -not $_.Network } | Select-Object -First 1
    if ($usb) { Write-StartLog 'Gerät: USB'; return @($usb.Id, $usb.Serial) }

    # 5./6. Kabelloses Debugging (mDNS) oder neue IP im Heimnetz
    foreach ($t in (Get-NetworkTargets)) {
        $s = Connect-Device $t; if ($s) { Write-StartLog 'Gerät: Suche im Netz (mDNS/Heimnetz)'; return @($t, $s) }
    }
    Write-StartLog 'Suche im Netz (mDNS/Heimnetz): nichts gefunden'

    # 7. Kabelloses Debugging mit neuem Port auf der letzten IP
    $lastIp = $cfg.ip; if (-not $lastIp -and $cfg.addr) { $lastIp = ($cfg.addr -split ':')[0] }
    $w = Find-WirelessDebugging $lastIp
    Write-StartLog ('Portsuche Debugging über WLAN: ' + $(if ($w) { 'gefunden' } else { 'nichts gefunden' }))
    return $w
}

# ---------------------------------------------------------------- Nur koppeln (Menü im Infobereich)
# Das bisherige Gerät bleibt gemerkt, bis das neue verbunden ist
if ($Pair) {
    $newIp = Show-Pairing
    if (-not $newIp) { exit 1 }
    $old = $cfg.serial; $cfg.serial = $null; $new = $null
    $busy = [WinNative.BusyDialog]::Start($appName, (T 'Gekoppelt. Gerät wird verbunden …' 'Paired. Connecting to the device …'),
        (T 'Das dauert normalerweise nur wenige Sekunden.' 'This usually takes just a few seconds.'), 500)
    foreach ($t in @(Get-NetworkTargets | Where-Object { $_.StartsWith($newIp + ':') })) { $s = Connect-Device $t; if ($s) { $new = @($t, $s); break } }
    if (-not $new) { $new = Find-WirelessDebugging $newIp }
    $busy.Stop()
    if ($busy.Cancelled) { exit 1 }
    if (-not $new) {
        Write-StartLog 'Koppeln: gekoppelt, aber nicht verbunden'
        $page = New-Object WinNative.TaskDialogPage
        $page.Title = $appName; $page.Icon = [WinNative.TaskDialogIcon]::Warning
        $page.Instruction = T 'Gekoppelt, aber nicht verbunden' 'Paired, but not connected'
        $page.Content = T 'Ist „Debugging über WLAN“ am Gerät noch eingeschaltet? Koppeln Sie es danach noch einmal.' 'Is "Wireless debugging" still turned on on the device? Then pair it again.'
        $page.CommonButtons = [WinNative.TaskDialogButtons]::Close
        [void][WinNative.TaskDialog]::Show($page); exit 1
    }
    if ($new[1] -ne $old) { $cfg.win = $null }      # Fensterlage gilt nur für das bisherige Gerät
    $cfg.serial = $new[1]; $cfg.ip = $newIp; $cfg.addr = $new[0]; $cfg.model = Get-DeviceModel $new[0]
    Save-Config; Write-StartLog 'Koppeln: Gerät gemerkt'; exit 0
}

# ---------------------------------------------------------------- Gerät suchen
while ($true) {
    # Suchanzeige erscheint nur, wenn die Suche länger als 1,5 s dauert - mit Platzhalter gar nicht (er zeigt den Stand)
    $busyDelay = if ($Placeholder) { 3600000 } else { 1500 }
    $busy = [WinNative.BusyDialog]::Start($appName, (T 'Android-Gerät wird gesucht …' 'Looking for your Android device …'),
        (T 'Das dauert normalerweise nur wenige Sekunden.' 'This usually takes just a few seconds.'), $busyDelay)
    $found = Find-Device
    $busy.Stop()
    if ($busy.Cancelled) { exit }
    if (Test-PlaceholderClosedByUser) { Write-StartLog 'abgebrochen (Platzhalter geschlossen)'; exit }
    if ($found) { break }
    Write-StartLog 'kein Gerät gefunden'
    Close-Placeholder

    $page = New-Object WinNative.TaskDialogPage
    $page.Title = $appName
    $page.Icon = [WinNative.TaskDialogIcon]::Warning
    $page.Instruction = T 'Kein Android-Gerät gefunden' 'No Android device found'
    # Hinweis: Texte mit „…“ in einfachen Anführungszeichen (PowerShell 5.1 wertet „ und “ sonst als Stringende)
    $nl = [Environment]::NewLine
    $page.Content = T ('• Ist das Gerät eingeschaltet und im selben WLAN wie dieser PC (oder der PC im Hotspot des Handys)?' + $nl +
                       '• Erstes Mal: „Debugging über WLAN“ einschalten und mit „Gerät koppeln …“ verbinden – oder das Gerät einmal per USB-Kabel anschließen („USB-Debugging“).' + $nl +
                       '• Schon verbunden gewesen: Ist „Debugging über WLAN“ bzw. „USB-Debugging“ in den Entwickleroptionen noch eingeschaltet?') `
                      ('• Is the device turned on and on the same Wi-Fi network as this PC (or this PC on the hotspot of the phone)?' + $nl +
                       '• First time: turn on "Wireless debugging" and connect with "Pair device …" – or connect the device once with a USB cable ("USB debugging").' + $nl +
                       '• Connected before: is "Wireless debugging" or "USB debugging" still turned on in Developer options?')
    $page.Buttons.Add([WinNative.TaskDialogButton]::new(201, (T 'Gerät koppeln …' 'Pair device …')))
    $page.Buttons.Add([WinNative.TaskDialogButton]::new(200, (T 'Erneut suchen' 'Search again')))
    $page.CommonButtons = [WinNative.TaskDialogButtons]::Close
    $page.DefaultButton = if ($cfg.serial) { 200 } else { 201 }
    $choice = [WinNative.TaskDialog]::Show($page)
    if ($choice -eq 201) {
        $pairedIp = Show-Pairing
        if ($pairedIp) { $cfg.ip = $pairedIp; $cfg.addr = $null }   # danach: Port von Kabellosem Debugging auf dieser IP suchen
        continue
    }
    if ($choice -ne 200) { exit }
}
$target, $serial = $found
$ip = if ($target -match '^(?!127\.)(\d+\.\d+\.\d+\.\d+):') { $Matches[1] } else { $cfg.ip }
# Adresse von Kabellosem Debugging merken (Port <> 5555); bei USB/5555 die bisherige behalten
$addr = if ($target -match '^(?!127\.)\d+\.\d+\.\d+\.\d+:(\d+)$' -and [int]$Matches[1] -ne $port) { $target } else { $cfg.addr }
$cfg.serial = $serial; $cfg.ip = $ip; $cfg.addr = $addr

# Alles, was vom Gerät gebraucht wird, in einer einzigen Abfrage (jede adb-Abfrage kostet 0,1-0,3 s):
# Bildschirmgröße, Tastatur-Einstellung, Tastatur-App, Gerätename
$info = (Invoke-Adb -s $target shell "wm size; echo '#'; settings get secure show_ime_with_hard_keyboard; echo '#'; settings get secure default_input_method; echo '#'; getprop ro.product.model") -join "`n"
$parts = $info -split '(?m)^#\s*$'
$size = if ($parts.Count -ge 1) { $parts[0] -split "`n" } else { @() }
$imeNow  = if ($parts.Count -ge 2) { $parts[1].Trim() } else { '' }
$imeComp = if ($parts.Count -ge 3) { $parts[2].Trim() } else { '' }
$devModel = if ($parts.Count -ge 4) { $parts[3].Trim() } else { '' }
if ($devModel) { $cfg.model = $devModel }
Write-StartLog 'Geräte-Infos gelesen'

# Bildschirmgröße des Geräts (für das exakte Seitenverhältnis)
$devW = 0; $devH = 0
$line = ($size | Where-Object { $_ -match 'Override size' } | Select-Object -First 1)
if (-not $line) { $line = ($size | Where-Object { $_ -match 'Physical size' } | Select-Object -First 1) }
if ($line -match '(\d+)x(\d+)') { $devW = [int]$Matches[1]; $devH = [int]$Matches[2] }
if ($devW -le 0 -or $devH -le 0) { $devW = 9; $devH = 20 }
# "wm size" gilt für die natürliche Ausrichtung (beim Handy hochkant). Das Bild bleibt immer in dieser Ausrichtung
# (--capture-orientation=@0, siehe unten) - das Fenster hat damit immer dieselbe feste Größe, auch wenn das Gerät
# gedreht wird oder beim Start quer liegt.

# ---------------------------------------------------------------- Größe und Position
# Größtes ganzzahliges Vielfaches des gekürzten Seitenverhältnisses, das auf den Bildschirm passt
# (max. 80 % der Höhe, max. 1/3 der Breite) -> Bild ohne schwarze Ränder.
$dpi = [uint32]96
$wa  = [WinNative.Win]::PrimaryWorkArea([ref]$dpi)
$waW = $wa.R - $wa.L; $waH = $wa.B - $wa.T
$frame = New-Object WinNative.Win+RECT
[WinNative.Win]::AdjustWindowRectExForDpi([ref]$frame, 0x00CE0000, $false, 0, $dpi) | Out-Null   # Titelleiste + Rand (mit Ziehrahmen, ohne Maximieren)
$frameTop = -$frame.T; $frameH = $frame.B - $frame.T
$margin = [int](16 * $dpi / 96)
$maxH = [math]::Min([int]($waH * 0.8), $waH - $frameH - 2 * $margin)
$maxW = [math]::Max([int]($waW / 3) - 2 * $margin, [int]($waW * 0.25))

function Get-Gcd([int]$a, [int]$b) { while ($b -ne 0) { $t = $b; $b = $a % $b; $a = $t }; return $a }
$g = Get-Gcd $devW $devH
$bw = $devW / $g; $bh = $devH / $g
$k = [math]::Min([math]::Floor($maxH / $bh), [math]::Floor($maxW / $bw))
if ($k -ge 1) {
    $imgW = [int]($bw * $k); $imgH = [int]($bh * $k)
} else {
    $scale = [math]::Min($maxH / $devH, $maxW / $devW)
    $imgW = [int][math]::Round($devW * $scale); $imgH = [int][math]::Round($devH * $scale)
}
$third = [int]($waW / 3)
$posX  = $wa.L + $waW - $third + [int](($third - $imgW) / 2)
if ($posX + $imgW + $margin -gt $wa.R) { $posX = $wa.R - $margin - $imgW }
$posY  = $wa.T + [int](($waH - $imgH - $frameH) / 2) + $frameTop
# Für den Platzhalter beim nächsten Start merken (gilt nur, solange Arbeitsbereich und DPI gleich bleiben)
$cfg.win = (@($posX, $posY, $imgW, $imgH, $wa.L, $wa.T, $wa.R, $wa.B, $dpi) | ForEach-Object { [string][int]$_ }) -join ','
Save-Config

# ---------------------------------------------------------------- Bildschirmtastatur am Gerät ausblenden
# Die PC-Tastatur erscheint dem Gerät als echte Hardware-Tastatur (--keyboard=uhid). Zusätzlich wird für die
# Dauer der Sitzung „Bildschirmtastatur bei physischer Tastatur anzeigen“ ausgeschaltet. Der ursprüngliche Wert
# steht bis zur Wiederherstellung in ime-restore.json - so wird er auch nach einem Absturz beim nächsten
# Start/Ende zurückgesetzt.
$imeKey  = 'show_ime_with_hard_keyboard'
$imeFile = Join-Path $dataDir 'ime-restore.json'
function Get-ImeSetting { (Invoke-Adb -s $target shell settings get secure $imeKey | Select-Object -First 1).Trim() }
# Die Tastatur-App (z. B. Gboard) merkt sich, ob beim Start eine Hardware-Tastatur da war, und zeigt sonst
# weiter die volle Bildschirmtastatur. Deshalb nach dem Verbinden und nach dem Ende einmal neu starten
# (Android startet sie beim nächsten Textfeld von selbst wieder).
function Restart-Ime {
    $ime = $imeComp      # schon beim Start gelesen
    if (-not $ime) { $ime = (Invoke-Adb -s $target shell settings get secure default_input_method | Select-Object -First 1).Trim() }
    if ($ime -match '^([\w.]+)/') { Invoke-Adb -s $target shell am force-stop $Matches[1] | Out-Null }
}
function Restore-ImeSetting {
    if (-not (Test-Path $imeFile)) { return }
    try { $r = Get-Content $imeFile -Raw | ConvertFrom-Json } catch { Remove-Item $imeFile -Force; return }
    if ($r.serial -ne $serial) { return }                       # anderes Gerät: Datei für später behalten
    if ($r.value -eq 'null' -or -not $r.value) { Invoke-Adb -s $target shell settings delete secure $imeKey | Out-Null }
    else { Invoke-Adb -s $target shell settings put secure $imeKey $r.value | Out-Null }
    $now = Get-ImeSetting
    if ($now -eq $r.value -or ($r.value -eq 'null' -and $now -eq 'null')) { Remove-Item $imeFile -Force }
}
$imeOld = $null
if (Test-Path $imeFile) {
    # Von einer abgebrochenen Sitzung übrig: dieser Wert ist der ursprüngliche, nicht der aktuelle
    try { $r = Get-Content $imeFile -Raw | ConvertFrom-Json; if ($r.serial -eq $serial) { $imeOld = $r.value } } catch { }
}
if ($null -eq $imeOld) {
    $imeOld = $imeNow
    if ($imeOld -notmatch '^(0|1|null)$') { $imeOld = $null }  # nicht lesbar: Einstellung nicht anfassen
}
if ($null -ne $imeOld -and $imeOld -ne '0') {
    [pscustomobject]@{ serial = $serial; value = $imeOld } | ConvertTo-Json | Set-Content $imeFile -Encoding UTF8
    Invoke-Adb -s $target shell settings put secure $imeKey 0 | Out-Null
}

# ---------------------------------------------------------------- Hinweis „Debugging über WLAN verbunden“ ausblenden
# Android erlaubt kein Abschalten dieses Systemkanals (DEVELOPER_IMPORTANT). Die Benachrichtigung wird daher für
# 4 Stunden zurückgestellt und, solange das Fenster offen ist, jede Minute erneut, falls Android sie wieder zeigt.
# Erkannt am Kanal, nicht am Text - funktioniert also in jeder Sprache.
$notifScript = @'
key=$(dumpsys notification --noredact 2>/dev/null | sed -n '/Notification List:/,/Snoozed notifications/p' | awk '/NotificationRecord\(.*pkg=android .*channel=DEVELOPER_IMPORTANT/ { k=$0; sub(/.*key=/,"",k); sub(/:.*/,"",k); print k; exit }')
[ -n "$key" ] && cmd notification snooze --for "$1" "$key"
'@
$notifFile = Join-Path $dataDir 'phonecast_notif.sh'
# erst nach dem Öffnen des Fensters ausgeführt (siehe unten) - verzögert so nicht das Bild
function Hide-DebugNote { Invoke-Adb -s $target shell sh /data/local/tmp/phonecast_notif.sh 14400000 | Out-Null }

# --capture-orientation=@0: Bild fest in der natürlichen Ausrichtung des Geräts. Ohne das passt scrcpy 5 beim Drehen
# die Fenstergröße an (das Fenster wurde dabei klein und kam nicht mehr auf die alte Größe zurück).
$options = @("--serial=$target", "--keyboard=uhid", "--capture-orientation=@0", "--window-width=$imgW", "--window-height=$imgH", "--window-x=$posX", "--window-y=$posY")
$p = Start-Process -FilePath (Join-Path $dir 'scrcpy.exe') -ArgumentList $options -WorkingDirectory $dir -NoNewWindow -PassThru
Write-StartLog 'scrcpy gestartet'

# ---------------------------------------------------------------- Fenster einrichten
$h = [IntPtr]::Zero
for ($i = 0; $i -lt 600 -and -not $p.HasExited; $i++) {
    $h = [WinNative.Win]::FindWindowOfProcess($p.Id, 'SDL_app')
    if ($h -ne [IntPtr]::Zero) {
        $c = New-Object WinNative.Win+RECT; [WinNative.Win]::GetClientRect($h, [ref]$c) | Out-Null
        if ($c.R -gt 0 -and $c.B -gt 0) { break }
    }
    if (Test-PlaceholderClosedByUser) {                           # Nutzer hat den Platzhalter geschlossen
        Write-StartLog 'abgebrochen (Platzhalter geschlossen)'
        try { $p.Kill() } catch { }
        Restore-ImeSetting; exit
    }
    Start-Sleep -Milliseconds 50
}
if ($p.HasExited -or $h -eq [IntPtr]::Zero) { Write-StartLog 'scrcpy-Fenster nicht erschienen'; Close-Placeholder; Restore-ImeSetting; exit }
Write-StartLog 'scrcpy-Fenster da'

try { [WinNative.AppModel]::SetWindow($h, $appId, "`"$launcher`"", $appName, "$launcher,0") } catch { }

# Titelleiste passend zum Windows-Farbmodus (hell/dunkel)
$dark = [WinNative.Win]::AppsUseDarkMode()
[WinNative.Win]::SetDarkTitleBar($h, $dark)

# Nur den Maximieren-Knopf entfernen. Der Ziehrahmen bleibt, damit die Titelleiste die reguläre Windows-Höhe
# behält (Fenster ohne Ziehrahmen bekommen die schmalere Dialog-Titelleiste). Größe und Bild bleiben unverändert.
$GWL_STYLE = -16; $WS_MAXIMIZEBOX = 0x00010000
$style = [WinNative.Win]::GetWindowLong($h, $GWL_STYLE) -band (-bnot $WS_MAXIMIZEBOX)
[WinNative.Win]::SetWindowLong($h, $GWL_STYLE, $style) | Out-Null
# Fenstersymbol oben links: Klick öffnet kein Menü, Doppelklick schließt nicht (Symbol bleibt sichtbar);
# im Fenstermenü (Rechtsklick auf die Titelleiste, Alt+Leertaste) fehlen „Größe ändern“ und „Maximieren“
[WinNative.Win]::LockSystemMenu($h)
# SWP_NOMOVE|SWP_NOSIZE|SWP_NOZORDER|SWP_NOACTIVATE|SWP_FRAMECHANGED
[WinNative.Win]::SetWindowPos($h, [IntPtr]::Zero, 0, 0, 0, 0, 0x0001 -bor 0x0002 -bor 0x0004 -bor 0x0010 -bor 0x0020) | Out-Null

# Platzhalter ablösen: wurde er verschoben, kommt das Bild an seine Stelle; dann nach vorne und Platzhalter schließen
if ($Placeholder) {
    $pr = New-Object WinNative.Win+RECT; $sr = New-Object WinNative.Win+RECT
    if ([WinNative.Win]::GetWindowRect([IntPtr]$Placeholder, [ref]$pr) -and [WinNative.Win]::GetWindowRect($h, [ref]$sr) -and
        ($pr.L -ne $sr.L -or $pr.T -ne $sr.T)) {
        [WinNative.Win]::SetWindowPos($h, [IntPtr]::Zero, $pr.L, $pr.T, 0, 0, 0x0001 -bor 0x0004 -bor 0x0010) | Out-Null   # NOSIZE|NOZORDER|NOACTIVATE
    }
}
if ($Placeholder) {
    # Der Platzhalter ist vorne: er gibt den Vordergrund selbst an das scrcpy-Fenster ab und schließt sich
    [WinNative.Win]::PostMessage([IntPtr]$Placeholder, 0x8001, $h, [IntPtr]::Zero) | Out-Null
    $Placeholder = 0
}
Write-StartLog 'Fenster fertig'

# Hardware-Tastatur ist jetzt verbunden: Tastatur-App neu starten, damit sie das erkennt
Start-Sleep -Milliseconds 500
Restart-Ime
# Hinweis „Debugging über WLAN verbunden“ zurückstellen (Skript einmal aufs Gerät kopieren)
[System.IO.File]::WriteAllText($notifFile, ($notifScript -replace "`r`n", "`n"))
Invoke-Adb -s $target push $notifFile /data/local/tmp/phonecast_notif.sh | Out-Null
Hide-DebugNote
Write-StartLog 'Tastatur und Hinweis erledigt'

# Feste Größe: Ziehen am Rand, Andocken und Maximieren werden sofort zurückgesetzt, Verschieben bleibt möglich
$sizeLock = [WinNative.SizeLock]::Start($h, $p.Id)
# Solange scrcpy läuft: bei Wechsel hell/dunkel die Titelleiste nachziehen
$tick = 0
while (-not $p.HasExited) {
    Start-Sleep -Seconds 2
    if ((++$tick % 30) -eq 0) { Hide-DebugNote }      # jede Minute
    $now = [WinNative.Win]::AppsUseDarkMode()
    if ($now -ne $dark) {
        $dark = $now
        [WinNative.Win]::SetDarkTitleBar($h, $dark)
        [WinNative.Win]::LockSystemMenu($h)           # nach einem Themenwechsel vorsichtshalber erneut
        [WinNative.Win]::SetWindowPos($h, [IntPtr]::Zero, 0, 0, 0, 0, 0x0001 -bor 0x0002 -bor 0x0004 -bor 0x0010 -bor 0x0020) | Out-Null
    }
}
Restore-ImeSetting
Restart-Ime          # Hardware-Tastatur ist weg: Tastatur-App wieder im normalen Modus starten
$mutex.ReleaseMutex()
