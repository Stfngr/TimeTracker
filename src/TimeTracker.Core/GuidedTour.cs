namespace TimeTracker.Core;

public sealed record TourStep(string Anchor, string Title, string Description, Version? IntroducedIn = null);

public static class GuidedTour
{
    public static Version FirstTourVersion { get; } = new(1, 4, 0);

    private static readonly TourStep[] Steps =
    [
        new("tracking", "Arbeitszeit erfassen", "Mit Start beginnt ein Arbeitsblock. Mit Stopp schließt du ihn ab. Für eine Pause stoppst du und startest danach einen neuen Block."),
        new("stop", "Neustart und lange Arbeitsblöcke", "Ein offener Block läuft nach PC-Neustart oder Update weiter. Nach mehr als 12 Stunden kannst du beim Stoppen das tatsächliche Ende wählen.", new Version(1, 3, 0)),
        new("notes", "Notizen zum Arbeitsblock", "Schreib deine Notiz während der Erfassung. Beim Stoppen wird sie mit dem Arbeitsblock gespeichert."),
        new("day", "Tagesübersicht und Sollzeit", "Wähle ein Datum oder springe mit Heute zurück. Mit eingestellter Sollzeit siehst du werktags von Montag bis Freitag auch den Saldo.", new Version(1, 3, 0)),
        new("editing", "Arbeitsblöcke korrigieren", "Mit Nachtragen erfasst du einen vergessenen Block. Datum, Stunde und Minute wählst du im Dialog. Wähle einen vorhandenen Block in der Liste aus, um ihn zu bearbeiten oder zu löschen."),
        new("report", "Arbeitszeitübersicht", "Zeige deine Arbeitsblöcke nach Tagen gruppiert: für einen Monat, eine Woche oder alle Einträge. Den gewählten Zeitraum kannst du als CSV oder PDF exportieren.", new Version(1, 5, 0)),
        new("settings", "Einführung und Hilfe", "Öffne die Einstellungen für Sollzeit, Dunkelmodus oder Autostart. Dort kannst du auch die komplette Einführung erneut starten.", FirstTourVersion),
        new("tray", "TimeTracker im Infobereich", "Beim Schließen des Fensters läuft TimeTracker im Infobereich weiter. Über das Uhrsymbol kannst du ihn wieder öffnen oder beenden. Ein offener Block bleibt dabei erhalten."),
    ];

    public static IReadOnlyList<TourStep> FullTour() => Array.AsReadOnly(Steps);

    public static IReadOnlyList<TourStep> ForStartup(Version current, Version? previous) => previous is null
        ? FullTour()
        : Steps.Where(step => step.IntroducedIn is { } version && version > previous && version <= current).ToArray();
}
