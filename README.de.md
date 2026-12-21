# WALLPAPERmanager

[English](README.md) | **Deutsch**

WALLPAPERmanager ist eine kleine Tray-App für Windows 11, die Videos (MP4, M4V, MOV, WMV, MKV, AVI) als Desktop-Hintergrund abspielt, hinter den Desktop-Symbolen, oder Videos und Bilder als Pinwand anordnet.

## Was es kann

- **Originaldateien:** Die Videos werden direkt vom gewählten Pfad gelesen. Es wird nichts kopiert und nichts zwischengespeichert.
  Gespeichert wird nur in `%APPDATA%\WALLPAPERmanager\`: `settings.json` (Pfade und Optionen), `notes.json` (Desktop-Notizen) und `previews\` (Vorschaubilder der Wallpaper-Sammlung).
- **Sparsam:** Media Foundation (MFPlay/EVR) mit Hardware-Videodekodierung über die Grafikkarte.
  Das Video pausiert automatisch, wenn der Desktop verdeckt ist (maximiertes oder Vollbild-Fenster), bei gesperrtem PC und optional im Akkubetrieb. Pausiert heißt: keine Dekodierung, 0 % CPU.
- **Ordner:** Alle Videos im Ordner laufen nacheinander (nach Name oder zufällig). Neue Dateien werden beim nächsten Durchlauf erkannt.
- **Kacheln** (Optionen → Skalierung → Kacheln): mehrere Videos nebeneinander, z. B. Hochkant-Videos vom Handy.
  - *Anzahl:* automatisch (aus dem Seitenverhältnis, z. B. 3 Hochkant-Videos auf 16:9) oder fest 2–6.
  - *Gleiches Video* in allen Kacheln (Standard) oder *verschiedene Videos aus dem Ordner*: Jede Kachel spielt das nächste Video im Ordner, das gerade nicht in einer anderen Kachel läuft.
  - Jede Kachel dekodiert ihr Video separat (Hardware), die Last steigt also mit der Anzahl. Ton nur aus der ersten Kachel.
  - Drehungs-Metadaten von Handyvideos werden berücksichtigt.

- **Pinwand:** Videos, Bilder und Ordner frei anordnen – beliebig groß (höchstens Bildschirmgröße), gedreht und überlappend, mit Schatten, auf einer Hintergrundfarbe oder einem Hintergrundbild.
  - Rahmenstile: Schmal, Klassisch, Breit, Polaroid, Abgerundet, Passepartout, Filmstreifen, Kontur – in frei wählbaren Farben; dazu getrennt wählbar eine Befestigung (Pinnnadeln, Klebeband in verschiedenen Varianten, Büroklammer).
  - Rahmenformen: Rechteck, Kreis, Oval, Stern (Zackenzahl und -tiefe einstellbar), Herz und Vieleck – das Video wird in die Form ausgestanzt, Rand und Schatten folgen dem Umriss.
  - Rahmen-Materialien: Gold, Silber, Chrom, Kupfer, Messing, Eiche, Nussbaum, Kirsche oder glänzender Lack in der Rahmenfarbe – mit Licht von oben links und wählbarem Profil (gewölbt, flach mit Fase, flach). Die Holzmaserung läuft entlang der Leiste, an den Ecken mit Gehrungsfuge.
  - Rahmenbreite je Element frei einstellbar (25 % bis 400 % der Standardbreite des Stils).
  - Editor mit Live-Vorschau auf dem Desktop: verschieben, skalieren, drehen, Ebenen, Rückgängig/Wiederholen, Drag & Drop aus dem Explorer.
  - Ein Ordner-Element zeigt seine Videos und Bilder nacheinander, nach Name oder zufällig. Mehrere Elemente mit demselben Ordner zeigen verschiedene Dateien.
  - Die Quelle eines Rahmens (Video, Bild oder Ordner) lässt sich austauschen, ohne den Rahmen neu anzulegen – im Editor und direkt im Rahmen-Menü auf dem Desktop.
  - **Marker A/B** für einzeln gewählte Videos: Das Video läuft dann nur zwischen den beiden Markern in Schleife. Einstellen per Schieberegler-Fenster (Griffe ziehen oder Leiste anklicken, Mausrad/Pfeiltasten für feine Schritte) oder direkt auf dem Desktop mit dem Mausrad. Die Marker-Zeiten stehen oben links im Rahmen.
  - Gezeichnet wird mit Direct3D/Direct2D in einem einzigen Fenster, Videos werden in Hardware dekodiert (Media Engine). Höchstens 30 Bilder pro Sekunde, ohne bewegte Inhalte kein Neuzeichnen.

- **Wallpaper-Sammlung:** Konfigurationen (Pinwand, Bild, Video, Ordner) mit Namen und Vorschaubild speichern. Linksklick aktiviert, Rechtsklick öffnet die Einstellungen.
- **Mehrere Windows-Desktops** (Win + Tab): Die App erkennt den aktiven virtuellen Desktop und zeigt dort, was du für ihn gewählt hast – eine Konfiguration, den Windows-Hintergrund oder gar nichts („App hier nicht aktiv“). Auch Notizen an/aus, Weihnachtsfiguren, angehaltene Rahmen und Zeitlupe gelten je Desktop. Übersicht unter Einstellungen → Desktops, abschaltbar.
- **Bild oder Ordner im Vollbild:** ein Bild oder Videos und Bilder eines Ordners nacheinander über den ganzen Bildschirm.
- **Szenen:** bewegte Hintergründe, live auf der Grafikkarte gerechnet – Polarlicht über dem See, Berge im Nebel, Meer, Wolkenhimmel, Farbfluss. Keine Dateien, kein Download.
  - Tagesverlauf: Licht und Farben folgen dem Sonnenstand – Morgenrot, Tag, Abendrot, Nacht mit Mond und Sternen. Oder fest Morgen, Tag, Abend oder Nacht.
  - Im Vollbild oder als bewegter Hintergrund einer Pinwand. Höchstens 30 Bilder/s, bei verdecktem Desktop steht die Szene still.
- **Desktop-Notizen:** Doppelklick auf eine freie Stelle des Desktops erzeugt eine Notiz – als Ersatz für Klebezettel am Bildschirmrand. Notizen liegen über den Desktop-Symbolen, gelten unabhängig vom gewählten Hintergrund und lassen sich im Tray-Menü abschalten.
  - Text, angehängte Dateien oder Ordner (per Büroklammer oder Drag & Drop), die sich per Klick öffnen; fehlende Dateien werden grau angezeigt.
  - Schriftart, Stil (fett, kursiv, unterstrichen, durchgestrichen), Schriftgröße und Schriftfarbe je Notiz (Knopf „Aa“ beim Bearbeiten, Strg + B/I/U, Strg + Plus/Minus, oder Rechtsklick → Schrift).
  - Absätze linksbündig, zentriert oder rechtsbündig, dazu Aufzählungen (Leiste unten beim Bearbeiten, Strg + L/E/R, Strg + Umschalt + L; für die ganze Notiz: Rechtsklick → Absatz).
  - Sechs Farben, verschieben an der Kopfzeile, Größe an allen Kanten und Ecken (auch beim Bearbeiten über den Griff unten rechts), + legt eine neue Notiz daneben an, × löscht.
  - Gespeichert in einer eigenen Datei `notes.json`.
- **Weihnachtsfiguren** (abschaltbar, standardmäßig aus): kleine animierte Weihnachtsmänner und Weihnachtsfrauen wandern zufällig über den Desktop, bleiben stehen und winken; ab und zu fliegt ein Schlitten mit Rentieren vorbei. Drei verschiedene Weihnachtsfrauen drehen sich und hüpfen auch, auf Wunsch mit Namen auf der Mütze. Figuren, Anzahl, Größe und Namen einstellbar. Sie laufen über jedem Hintergrund, hinter allen Fenstern, und lassen sich durchklicken.
- **Autostart:** Der Autostart-Eintrag zeigt immer auf die zuletzt gestartete Programmversion.

## Bedienung

- Linksklick auf das Tray-Symbol: Pause / weiter
- Rechtsklick: Menü mit dem aktuellen Inhalt (Pinwand-Name oder Datei) in der ersten Zeile, Wallpaper-Sammlung, Konfiguration, Video wählen, Ordner wählen, Pinwand anzeigen/bearbeiten, Szenen (mit Tageszeit), Notizen, Weihnachtsfiguren, Einstellungen, Windows-Hintergrund anzeigen, Über, Beenden. „Nächstes Video“ erscheint nur bei einem Ordner ohne Pinwand, „Aktuelle Datei im Explorer zeigen“ nur ohne Pinwand.
- Einstellungen: Allgemein, Desktops, Darstellung (Skalierung, Kacheln), Pinwand (Bildrate), Szenen, Weihnachten, Ton (Lautstärke), Energie sparen, Info
- Pinwand auf dem Desktop: Mittelklick auf einen Rahmen hält ihn an (lädt dann nichts nach), Mausrad spult den angehaltenen Rahmen vor/zurück (Umschalt = größere Schritte).
- Alt + Linksklick (auf eine Stelle ohne Desktop-Symbol; nochmal Alt + Linksklick schließt es) oder Umschalt + Mittelklick: Rahmen-Menü – Quelle ändern, Bildausschnitt verschieben und zoomen (ziehen bzw. Mausrad, Mittelklick = fertig), nächstes Video (bei Ordnern), Schleife vor/zurück mit 0,1× bis 4× (unter 0,5× in 0,1er-Schritten; das Mausrad ändert dann das Tempo und kehrt unterhalb von 0,1× die Richtung um), Marker A/B mit Schieberegler oder Mausrad einstellen, nur zwischen A und B abspielen, Marker löschen.
- Doppelklick auf eine freie Desktop-Stelle: neue Notiz. Klick auf eine Notiz bearbeitet sie, Rechtsklick öffnet ihr Menü (Farbe, Schrift, Absatz, neue Notiz, löschen, alle ausblenden).
- `WALLPAPERmanager.exe --editor` öffnet direkt den Pinwand-Editor, `--settings` die Einstellungen, `--gallery` die Wallpaper-Sammlung.

## Bauen

Benötigt das [.NET 8 SDK](https://dotnet.microsoft.com/) (zum Ausführen reicht die .NET 8 Desktop Runtime).

```powershell
dotnet publish -c Release -p:PublishSingleFile=true -o publish
```

Ergebnis: `publish\WALLPAPERmanager.exe`. Fehlerprotokoll: `%TEMP%\WALLPAPERmanager.log`.

Ein erfolgreicher Release-Build mit Einzeldatei-Veröffentlichung im Projektordner
`publish` entfernt unter Windows bekannte Build- und Testdateien aus `bin`,
`bin-test` und `obj\Release`. Die ausführbare Datei liegt danach in `publish`.
Debug-Builds, Vorschauen und NuGet-Daten bleiben erhalten. Wer die Release-Dateien
in `bin` für weitere Tests benötigt, ergänzt `-p:AutoCleanRelease=false`.

## Versionen

Bei jeder Änderung zählt die letzte Stelle der Versionsnummer hoch (1.0.001, 1.0.002, …). Die Nummer steht in `WALLPAPERmanager.csproj` (`<Version>1.0.1</Version>` = 1.0.001). Was sich geändert hat, steht in [CHANGELOG.md](CHANGELOG.md) und im Programm unter „Über“. Der Build bricht ab, wenn der oberste Eintrag der Änderungsliste nicht zur Version passt.
