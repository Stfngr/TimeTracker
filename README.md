# TimeTracker

[![Security scans](https://github.com/Stfngr/TimeTracker/actions/workflows/security-scans.yml/badge.svg?branch=main&event=push)](https://github.com/Stfngr/TimeTracker/actions/workflows/security-scans.yml)

Eine kleine Windows-App für die lokale Arbeitszeiterfassung. Sie verwendet WPF und SQLite; es ist kein Konto oder Server erforderlich.

## Lizenz

TimeTracker steht unter der [MIT-Lizenz](LICENSE) (Copyright © 2026 Stfngr). Die [Drittanbieter-Hinweise](THIRD-PARTY-NOTICES.txt) und zugehörigen Lizenztexte werden mit dem Installer und der portablen Ausgabe ausgeliefert.

## Installieren und aktualisieren

1. Öffne [GitHub Releases](https://github.com/Stfngr/TimeTracker/releases) und lade `TimeTracker-Setup-<Version>-win-x64.exe` aus den Release-Dateien herunter. Das Repository ist öffentlich; für den Download ist kein GitHub-Konto nötig.
2. Starte den Installer. Die App wird für deinen Benutzer installiert und ist danach im Windows-Startmenü verfügbar. Der Installer enthält .NET; eine separate Laufzeit und Administratorrechte sind nicht nötig. Unterstützt werden Windows 10 22H2 und Windows 11 (x64). Der Installer ist nicht signiert; Windows kann deshalb eine SmartScreen-Warnung zeigen.
3. Für ein Update starte den neueren Installer. Er kann eine laufende TimeTracker-Instanz für das Update automatisch schliessen. Falls das nicht klappt, beende die App über **Uhrsymbol → Beenden**. Eine Deinstallation ist nicht nötig. Seit Version 1.3.0 bleibt ein laufender Arbeitsblock beim Beenden offen. Beim Wechsel von einer älteren Version beendet diese den Block noch.

TimeTracker prüft automatisch und bei bestehender Internetverbindung höchstens alle 12 Stunden, ob auf GitHub eine neuere stabile Version veröffentlicht wurde. Unter **Einstellungen → Jetzt nach Updates suchen** kannst du unabhängig vom automatischen Intervall sofort prüfen. Wenn ein Update verfügbar ist, führt der Hinweis zur GitHub-Release-Seite. TimeTracker lädt oder installiert nichts automatisch.

**Deine Daten bleiben erhalten.** Die SQLite-Datenbank liegt unter `%LOCALAPPDATA%\TimeTracker\arbeitszeit.sqlite`, unabhängig vom Programmordner `%LOCALAPPDATA%\Programs\TimeTracker`. Installation, Update und Deinstallation ersetzen oder löschen die Datenbank nicht. Das gilt auch beim Umstieg von der losen `.exe`. Schließe TimeTracker vollständig, bevor du die Datei für eine Sicherung kopierst.

## Lokal entwickeln

Voraussetzung: Windows und das .NET-10-SDK. Im Projektordner:

```powershell
dotnet run --project src/TimeTracker
```

Für eine ausführbare x64-Version inklusive .NET-Laufzeit:

```powershell
dotnet publish src/TimeTracker -c Release -r win-x64 --self-contained
```

Starte `TimeTracker.exe` im erzeugten `publish`-Ordner. Wenn du den Ordner nach dem Aktivieren des Windows-Autostarts verschiebst, speichere die Autostart-Einstellung am neuen Ort erneut.

## Bedienung

- **Start** und **Stopp** erfassen einen Arbeitsblock. Für eine Pause stoppe die Erfassung und starte anschließend einen neuen Block.
- In der **Tagesübersicht** kannst du Arbeitsblöcke nachtragen, korrigieren oder löschen. Wähle Datumswerte über das Kalendersymbol und Uhrzeiten über die Listen für Stunde und Minute. Für einen Block über Mitternacht kannst du ein anderes Enddatum auswählen. Für Summen zählt der jeweilige Teil des Blocks pro Kalendertag.
- Jeder **Arbeitsblock** hat seine eigene Notiz. Während der Erfassung kannst du sie im Hauptfenster schreiben. **Stopp** speichert Arbeitszeit und Notiz gemeinsam und leert das Eingabefeld erst nach erfolgreichem Speichern. Beim Nachtragen oder Bearbeiten gibt es ein eigenes Notizfeld. Tagesnotizen aus früheren Versionen bleiben separat unter **Alte Tagesnotiz** lesbar.
- Die **Arbeitszeitübersicht** öffnet sich im selben Fenster. Wähle **Monat**, **Woche** (ab Montag) oder **Alle**. Tage sind getrennt und zeigen ihre Summe; pro Arbeitsblock siehst du Start, Ende, Industriestunden und Notiz. Blöcke über Mitternacht erscheinen aufgeteilt an den jeweiligen Tagen. Mit **Zurück zur Zeiterfassung** gelangst du zur Hauptansicht, ohne eine laufende Erfassung zu unterbrechen.
- **CSV exportieren…** und **PDF exportieren…** speichern die Arbeitsblöcke des angezeigten Zeitraums. Die CSV enthält eine Zeile pro angezeigtem Block oder Tagesabschnitt; das PDF gruppiert nach Tagen und wiederholt die Spaltenüberschriften auf jeder Seite. Notizen (einschließlich alter Tagesnotizen) sind optional. Eine laufende Erfassung wird mit dem angezeigten Stand exportiert; mit **Aktualisieren** kannst du vor dem Export einen neueren Stand laden.
- Der Timer zeigt volle Minuten und einen grünen Status, solange die Erfassung läuft. Beim Stopp wird die Anzeige auf die nächste volle Minute gerundet (ab 30 Sekunden aufwärts); die exakten Zeiten bleiben gespeichert.
- Das **Schließen** des Fensters blendet es aus; das **Uhrsymbol** im Windows-Infobereich öffnet es wieder. Bei **Beenden**, einem Windows-Neustart oder einem Update bleibt ein laufender Arbeitsblock samt gespeichertem Notizentwurf offen. Beim nächsten Start läuft er mit derselben Startzeit weiter. Die Zeit dazwischen zählt mit.
- Wenn ein Arbeitsblock länger als **12 Stunden** läuft, fragt TimeTracker erst beim Klick auf **Stopp** nach. Du kannst ihn sofort stoppen, weiterlaufen lassen oder das tatsächliche Enddatum und die Endzeit über die Datumsauswahl und den Time Picker festlegen.
- Unter **Einstellungen → Farbschema** wählst du **Hell**, **Dunkel**, **Noser** oder **08Eins**. Noser färbt Kopfleisten, Tagesüberschriften und die Start-Schaltfläche orange, 08Eins limegrün. Bei beiden Farbschemata bleiben Tabellen und Notizfelder hell. Die Auswahl wird beim Speichern sofort übernommen und bleibt nach einem Neustart erhalten; ein bestehender Dunkelmodus bleibt beim Update aktiv.
- Unter **Einstellungen → Tägliche Sollzeit (Industriestunden)** kannst du z. B. `7,75` für 7 Stunden und 45 Minuten eingeben. Montags bis freitags zeigt die Tagesübersicht zusätzlich zur erfassten Zeit den Saldo (Ist minus Soll) für den ausgewählten Tag an. Während einer laufenden Erfassung aktualisiert sich der Saldo automatisch. Ohne Sollzeit und am Wochenende wird nur die erfasste Zeit angezeigt.
- **Mit Windows starten** ist standardmäßig aus und lässt sich in den Einstellungen aktivieren. Nach der Windows-Anmeldung öffnet sich das Hauptfenster, ohne eine neue Erfassung zu starten. Beim Update per Installer wird ein bestehender Autostart automatisch umgestellt. Bei einer portablen Version speichere die bereits aktivierte Einstellung nach dem Update einmal erneut.
- Unter **Einstellungen → Datenverwaltung → Datenbank löschen…** kannst du alle Arbeitszeiten und Notizen sowie die gespeicherten Einstellungen für Farbschema und Sollzeit entfernen. Stoppe zuerst die Erfassung und bestätige mit `LÖSCHEN`. Diese Aktion lässt sich nicht rückgängig machen. TimeTracker beendet sich und legt beim nächsten Start eine leere Datenbank an. Exportierte Dateien und die Windows-Autostart-Einstellung bleiben unverändert.

## Einführung und Vorschau

Beim ersten Öffnen führt die **Einführung** durch die Bedienung. Nach einem Update zeigt TimeTracker nur Neuerungen seit der zuletzt bestätigten Einführung beziehungsweise der zuvor installierten Version. Über **Alles überspringen** kannst du die automatische Einführung abschließen; über **Einstellungen → Einführung erneut starten** zeigst du jederzeit wieder alle Schritte an. Pro Schritt erscheinen ein leuchtender Infopunkt und eine Sprechblase direkt am erklärten Bedienelement. Außerhalb der Tour sind sie nicht sichtbar.

Erstelle die portable Windows-x64-Vorschau mit `./scripts/Build-TourPreview.ps1`. Entpacke `artifacts/TimeTracker-TourPreview-win-x64.zip` und starte `TimeTracker-TourPreview.exe`. Du kannst Erststart, Update von 1.2.0 und Wiederholung simulieren. Die Vorschau kann neben einer regulären Installation laufen, verwendet nur flüchtige Beispieldaten und schreibt keine Arbeitszeitdatenbank, Autostart-Einstellung oder Exportdatei.

## Tests und Releases

```powershell
dotnet test TimeTracker.slnx -c Release
```

Für ein Release nach dem Merge setze [`.github/release-version`](.github/release-version) im Pull Request auf eine neue Version im Format `vMAJOR.MINOR.PATCH`. Sobald die Änderung auf `main` landet, testet GitHub Actions den Merge-Stand, baut den Windows-Installer und veröffentlicht Installer und SHA-256-Prüfsumme als GitHub Release. Der Workflow legt das Tag erst nach einem erfolgreichen Build an. Änderungen auf `main` ohne Änderung an `.github/release-version` lösen kein Release aus.

Alternativ kannst du den gewünschten Commit auf `main` weiterhin manuell mit einem neuen Tag markieren:

```powershell
git tag -a v1.0.0 -m "TimeTracker 1.0.0"
git push origin v1.0.0
```

Ein manuell gepushtes Tag startet denselben Workflow [Windows release](.github/workflows/release.yml). Für ein Vorabrelease kannst du einen Branch-Commit mit `vMAJOR.MINOR.PATCH-preview` taggen. Das Vorabrelease wird nicht im normalen Update-Kanal angeboten. Verwende für jede Veröffentlichung eine neue numerische Version, damit der Installer des späteren regulären Releases eine höhere Version hat.

### Sicherheitsprüfungen

[Security scans](https://github.com/Stfngr/TimeTracker/actions/workflows/security-scans.yml) zeigt die CodeQL-Läufe für C# und GitHub Actions. Bei Pull Requests prüft zusätzlich Dependency Review neu eingeführte Abhängigkeiten auf bekannte Schwachstellen. Dependabot meldet bekannte Schwachstellen in bestehenden Abhängigkeiten an die Maintainer.

Vor jeder Veröffentlichung prüft ClamAV die Programmdateien und die fertige Setup-Datei. Ein Fund oder Scanfehler stoppt den Release-Workflow. Die Release-Notizen verlinken den konkreten Prüflauf. Ein Scan ohne Funde ist keine Garantie für Fehler- oder Schadsoftwarefreiheit.

Mit lokal installiertem **Inno Setup 6** kannst du den Installer auch ohne GitHub bauen:

```powershell
./scripts/Build-Installer.ps1 -Version 1.0.0
```

Falls `ISCC.exe` nicht im Standardpfad liegt, gib ihn mit `-CompilerPath` an. Installer und Prüfsumme landen unter `artifacts/installer/`.
