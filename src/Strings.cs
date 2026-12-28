using System;
using System.Collections.Generic;
using System.Globalization;
using Microsoft.Win32;

namespace TrayDisplays
{
    // UI strings in English (US), French and German.
    // The language follows Windows (CurrentUICulture, English when unsupported) unless one is picked
    // in the tray menu; that choice is kept in HKCU\Software\TrayDisplays.
    internal static class L
    {
        public const string Auto = "auto";

        // Same order as the translations in the table below.
        public static readonly string[] Codes = { "en", "fr", "de" };
        public static readonly string[] Names = { "English (US)", "Français", "Deutsch" };

        private const string SettingsKey = @"Software\TrayDisplays";
        private const string SettingsValue = "Language";

        private static string _setting = Auto;
        private static int _index = 0;

        // Current choice: Auto or one of Codes.
        public static string Setting
        {
            get { return _setting; }
        }

        // Applies the saved choice.
        public static void Load()
        {
            string saved = null;
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(SettingsKey))
                {
                    if (key != null) saved = key.GetValue(SettingsValue) as string;
                }
            }
            catch (Exception)
            {
                // unreadable registry: follow Windows
            }
            Use(saved);
        }

        // Applies and remembers a choice.
        public static void Save(string code)
        {
            Use(code);
            try
            {
                using (RegistryKey key = Registry.CurrentUser.CreateSubKey(SettingsKey))
                {
                    key.SetValue(SettingsValue, _setting);
                }
            }
            catch (Exception)
            {
                // the choice still applies until the application exits
            }
        }

        // Applies a choice without remembering it (--lang); anything unknown means Auto.
        public static void Use(string code)
        {
            string wanted = (code ?? Auto).ToLowerInvariant();
            int index = Array.IndexOf(Codes, wanted);
            _setting = index >= 0 ? wanted : Auto;
            if (index < 0)
            {
                index = Array.IndexOf(Codes, CultureInfo.CurrentUICulture.TwoLetterISOLanguageName);
            }
            _index = Math.Max(0, index);
        }

        public static string T(string key)
        {
            return Table[key][_index];
        }

        public static string T(string key, params object[] args)
        {
            return string.Format(T(key), args);
        }

        // key -> { English, French, German }
        private static readonly Dictionary<string, string[]> Table = new Dictionary<string, string[]>
        {
            // Tray icon and menu
            { "tray.tooltip", new[] {
                "Connected displays — click to show",
                "Écrans connectés — clic pour afficher",
                "Angeschlossene Bildschirme — zum Anzeigen klicken" } },
            { "menu.show", new[] { "Show displays", "Afficher les écrans", "Bildschirme anzeigen" } },
            { "menu.off", new[] { "{0} · off", "{0} · coupé", "{0} · aus" } },
            { "menu.primary", new[] { "Main display: {0}", "Écran principal : {0}", "Hauptbildschirm: {0}" } },
            { "menu.restoreAll", new[] {
                "Turn all displays back on", "Réactiver tous les écrans", "Alle Bildschirme wieder einschalten" } },
            { "menu.language", new[] { "Language", "Langue", "Sprache" } },
            { "menu.languageAuto", new[] { "Automatic (Windows)", "Automatique (Windows)", "Automatisch (Windows)" } },
            { "menu.quit", new[] { "Quit", "Quitter", "Beenden" } },

            // Panel
            { "popup.none", new[] { "No display detected", "Aucun écran détecté", "Kein Bildschirm erkannt" } },
            { "popup.connectedOne", new[] { "{0} display connected", "{0} écran connecté", "{0} Bildschirm verbunden" } },
            { "popup.connectedMany", new[] { "{0} displays connected", "{0} écrans connectés", "{0} Bildschirme verbunden" } },
            { "popup.main", new[] { "Main: {0}", "Principal : {0}", "Hauptbildschirm: {0}" } },
            { "popup.offOne", new[] { "{0} off", "{0} coupé", "{0} ausgeschaltet" } },
            { "popup.offMany", new[] { "{0} off", "{0} coupés", "{0} ausgeschaltet" } },
            { "popup.close", new[] { "Close", "Fermer", "Schließen" } },
            { "popup.restoreAll", new[] { "All on", "Réactiver tout", "Alle einschalten" } },
            { "popup.hint", new[] {
                "Drag: move · Double-click: turn off / on · Right-click: main display",
                "Glisser : déplacer · Double-clic : couper / réactiver · Clic droit : écran principal",
                "Ziehen: verschieben · Doppelklick: aus / ein · Rechtsklick: Hauptbildschirm" } },
            { "screen.off", new[] { "off", "coupé", "aus" } },
            { "screen.unnamed", new[] { "Display", "Écran", "Bildschirm" } },
            { "status.moved", new[] { "{0} moved.", "{0} déplacé.", "{0} verschoben." } },
            { "status.allOn", new[] {
                "All displays are back on.", "Tous les écrans réactivés.", "Alle Bildschirme wieder eingeschaltet." } },
            { "status.primary", new[] {
                "{0} is now the main display.", "{0} est maintenant l'écran principal.", "{0} ist jetzt der Hauptbildschirm." } },
            { "status.turnedOff", new[] { "{0} turned off.", "{0} coupé.", "{0} ausgeschaltet." } },
            { "status.turnedOn", new[] { "{0} turned on.", "{0} réactivé.", "{0} eingeschaltet." } },
            { "status.refreshFailed", new[] {
                "Could not read the displays: {0}",
                "Relecture des écrans impossible : {0}",
                "Bildschirme konnten nicht gelesen werden: {0}" } },

            // Display operations
            { "error.lastDisplay", new[] {
                "Cannot turn off every display: at least one must stay on.",
                "Impossible de couper tous les écrans : au moins un doit rester actif.",
                "Es können nicht alle Bildschirme ausgeschaltet werden: Mindestens einer muss aktiv bleiben." } },
            { "error.noPath", new[] {
                "No known path for this display: use \"Turn all displays back on\".",
                "Aucun chemin connu pour cet écran : utilisez « Réactiver tous les écrans ».",
                "Kein Pfad für diesen Bildschirm bekannt: Verwenden Sie „Alle Bildschirme wieder einschalten“." } },
            { "error.enableBeforePrimary", new[] {
                "Turn this display on before making it the main one.",
                "Réactivez d'abord cet écran avant de le définir comme principal.",
                "Schalten Sie diesen Bildschirm zuerst ein, bevor Sie ihn als Hauptbildschirm festlegen." } },
            { "error.enableBeforeMove", new[] {
                "Turn this display on before moving it.",
                "Réactivez d'abord cet écran avant de le déplacer.",
                "Schalten Sie diesen Bildschirm zuerst ein, bevor Sie ihn verschieben." } },
            { "error.notInConfig", new[] {
                "Display not found in the active configuration.",
                "Écran introuvable dans la configuration active.",
                "Bildschirm in der aktiven Konfiguration nicht gefunden." } },
            { "error.unavailable", new[] {
                "This display is no longer available (unplugged, or no free source).",
                "Cet écran n'est plus disponible (débranché ou sans source libre).",
                "Dieser Bildschirm ist nicht mehr verfügbar (getrennt oder keine freie Quelle)." } },
            { "error.validationRefused", new[] { "Validation refused: {0}", "Validation refusée : {0}", "Prüfung abgelehnt: {0}" } },
            { "error.applyRefused", new[] { "Change refused: {0}", "Application refusée : {0}", "Änderung abgelehnt: {0}" } },
            { "error.queryFailed", new[] {
                "QueryDisplayConfig failed", "QueryDisplayConfig a échoué", "QueryDisplayConfig ist fehlgeschlagen" } },

            // Windows error codes
            { "win.notFound", new[] { "no matching display", "aucun écran correspondant", "kein passender Bildschirm" } },
            { "win.genFailure", new[] {
                "the driver refused the configuration",
                "le pilote a refusé la configuration",
                "der Treiber hat die Konfiguration abgelehnt" } },
            { "win.notSupported", new[] { "operation not supported", "opération non supportée", "Vorgang nicht unterstützt" } },
            { "win.invalidParameter", new[] { "invalid configuration", "configuration invalide", "ungültige Konfiguration" } },
            { "win.smallBuffer", new[] { "buffer too small", "buffer trop petit", "Puffer zu klein" } },
            { "win.noMoreItems", new[] { "nothing to change", "rien à modifier", "nichts zu ändern" } },
            { "win.other", new[] { "Windows error {0}", "Erreur Windows {0}", "Windows-Fehler {0}" } },

            // Updates
            { "version.local", new[] { "local build", "build local", "lokaler Build" } },
            { "update.available", new[] {
                "Version {0} is available (current version: {1}).\n\nInstall it and restart the application?",
                "La version {0} est disponible (version actuelle : {1}).\n\nL'installer et redémarrer l'application ?",
                "Version {0} ist verfügbar (aktuelle Version: {1}).\n\nJetzt installieren und die Anwendung neu starten?" } },
            { "update.failed", new[] {
                "Update failed: {0}\n\nOpen the download page?",
                "Mise à jour impossible : {0}\n\nOuvrir la page de téléchargement ?",
                "Update fehlgeschlagen: {0}\n\nDownload-Seite öffnen?" } },
            { "update.badChecksum", new[] {
                "Wrong SHA256 checksum for {0}", "Empreinte SHA256 incorrecte pour {0}", "Falsche SHA256-Prüfsumme für {0}" } },
            { "update.noChecksum", new[] {
                "No SHA256 checksum for {0}", "Aucune empreinte SHA256 pour {0}", "Keine SHA256-Prüfsumme für {0}" } },
            { "update.missingExe", new[] {
                "{0} is missing from the archive", "{0} absent de l'archive", "{0} fehlt im Archiv" } },
        };
    }
}
