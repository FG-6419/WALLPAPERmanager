# WALLPAPERmanager

[English](README.md) | **Deutsch**

WALLPAPERmanager ist eine kleine Tray-App für Windows 11, die Videos (MP4, M4V, MOV, WMV, MKV, AVI) als Desktop-Hintergrund abspielt, hinter den Desktop-Symbolen.

## Was es kann

- **Originaldateien:** Die Videos werden direkt vom gewählten Pfad gelesen. Es wird nichts kopiert und nichts zwischengespeichert.
  Gespeichert wird nur `%APPDATA%\WALLPAPERmanager\settings.json` (Pfad und Optionen).
- **Sparsam:** Media Foundation (MFPlay/EVR) mit Hardware-Videodekodierung über die Grafikkarte.
  Das Video pausiert automatisch, wenn der Desktop verdeckt ist (maximiertes oder Vollbild-Fenster), bei gesperrtem PC und optional im Akkubetrieb. Pausiert heißt: keine Dekodierung, 0 % CPU.
- **Ordner:** Alle Videos im Ordner laufen nacheinander (nach Name oder zufällig). Neue Dateien werden beim nächsten Durchlauf erkannt.
- **Kacheln** (Optionen → Skalierung → Kacheln): mehrere Videos nebeneinander, z. B. Hochkant-Videos vom Handy.
  - *Anzahl:* automatisch (aus dem Seitenverhältnis, z. B. 3 Hochkant-Videos auf 16:9) oder fest 2–6.
  - *Gleiches Video* in allen Kacheln (Standard) oder *verschiedene Videos aus dem Ordner*: Jede Kachel spielt das nächste Video im Ordner, das gerade nicht in einer anderen Kachel läuft.
  - Jede Kachel dekodiert ihr Video separat (Hardware), die Last steigt also mit der Anzahl. Ton nur aus der ersten Kachel.
  - Drehungs-Metadaten von Handyvideos werden berücksichtigt.

## Bedienung

- Linksklick auf das Tray-Symbol: Pause / weiter
- Rechtsklick: Video wählen, Ordner wählen, nächstes Video, Optionen (Ton, Skalierung, Kacheln, alle Monitore, Autostart), Über, Beenden

## Bauen

Benötigt das [.NET 8 SDK](https://dotnet.microsoft.com/) (zum Ausführen reicht die .NET 8 Desktop Runtime).

```powershell
dotnet publish -c Release -p:PublishSingleFile=true -o publish
```

Ergebnis: `publish\WALLPAPERmanager.exe`. Fehlerprotokoll: `%TEMP%\WALLPAPERmanager.log`.

## Versionen

Bei jeder Änderung zählt die letzte Stelle der Versionsnummer hoch (1.0.001, 1.0.002, …). Die Nummer steht in `WALLPAPERmanager.csproj` (`<Version>1.0.1</Version>` = 1.0.001). Was sich geändert hat, steht in [CHANGELOG.md](CHANGELOG.md) und im Programm unter „Über“. Der Build bricht ab, wenn der oberste Eintrag der Änderungsliste nicht zur Version passt.
