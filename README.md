# AkkuTray

Leichtgewichtiges Windows-System-Tray-Tool, das den Akkustand drahtloser Geräte direkt in der Taskleiste anzeigt — ohne Installation und ohne externe Abhängigkeiten (.NET Framework 4.x).

## Funktionen
- **Universelle Geräte-Erkennung:**
  - **Windows Bluetooth / BLE:** Erkennt beliebige Bluetooth-Geräte mit Windows-Akkuanzeige (Headsets, Kopfhörer, Mäuse, Tastaturen, Controller usw.).
  - **Logitech HID++ 2.0:** Erkennt kompatible Logitech-Geräte über Bolt-, Unifying-, Lightspeed-Empfänger oder direkt per USB.
  - **Jabra USB / Link-Dongle:** Nutzt optional die installierte `libjabra.dll` (falls Jabra Direct vorhanden ist), mit automatischer Duplikat-Erkennung gegenüber Bluetooth.
- **Individuelle Taskleisten-Symbole:** Ein farbcodiertes Symbol mit Prozentzahl, Akkubalken, Ladesymbol und Geräte-Piktogramm pro ausgewähltem Gerät.
- **Einstellungen-Dialog:** Rechtsklick auf ein Symbol → *Einstellungen...* (oder Doppelklick):
  - Erkannte Geräte einzeln an- und abwählen
  - Warnschwelle für niedrigen Akku und Abfrage-Intervall konfigurieren
  - **Mit Windows starten:** Kopiert `AkkuTray.exe` automatisch nach `%LOCALAPPDATA%\AkkuTray\AkkuTray.exe` und verwaltet den Benutzer-Autostart (`HKCU\...\Run`).
- **Dauerhafte Konfiguration:** Einstellungen und Geräte-Auswahl werden unter `%LOCALAPPDATA%\AkkuTray\config.ini` gespeichert.

## Kompilieren

Benötigt nur den in Windows integrierten C#-Compiler (`csc.exe` aus .NET Framework 4.x):

```powershell
.\build.ps1
```

Anschließend einfach `AkkuTray.exe` starten.
