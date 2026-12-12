using System;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEngine;

// Dnevnik vožnje: jedna CSV datoteka po vožnji sa svim događajima važnim za istraživanje
// (početak i postavke scenarija, ograničenja i prekoračenja brzine, sudari, vraćanja na cestu,
// kritični događaji i reakcije vozača, svjetla, truba, trening, kraj sa sažetkom).
//
// Datoteka: u Editoru <projekt>/SessionLogs/, u buildu <persistentDataPath>/SessionLogs/
// Ime: voznja_GGGGMMDD_HHMMSS.csv ili voznja_<ispitanik>_GGGGMMDD_HHMMSS.csv (ime bez .csv = oznaka sesije).
// Pauza: redovi pauza / nastavak (t_ms teče i za vrijeme pauze, kao sat računala). Stupci (zarez, decimalna točka - za Excel/Python/R):
//   t_ms        - milisekunde od početka vožnje (Stopwatch - teče i dok je igra pauzirana)
//   sat         - sat računala s milisekundama (za usklađivanje s drugim uređajima)
//   dogadaj     - naziv događaja:
//                   vožnja:      pocetak, kraj, ogranicenje, prekoracenje_pocetak, prekoracenje_kraj,
//                                sudar, udarac_ograda, vracanje, svjetla, duga, snimka_zaslona
//                   truba:       truba, truba_kraj, truba_vozilu, truba_vozila
//                   kritični:    kd_pocetak, kd_reakcija, kd_kraj, kd_preskocen (CriticalEventManager);
//                                semafor_crveno, prolaz_na_crveno, zaustavljen, semafor_zeleno (tunel)
//                   trening:     trening_korak, trening_vodjeni_kraj (TrainingGuide)
//   brzina_kmh, ogranicenje_kmh, put_m - stanje u trenutku događaja
//   detalji     - dodatno, u obliku kljuc=vrijednost; kljuc=vrijednost
// Svaki redak se odmah zapisuje na disk (ako se igra sruši, podaci ostaju).
public static class SessionLog
{
    static StreamWriter writer;
    static System.Diagnostics.Stopwatch clock;

    public static string FilePath { get; private set; }
    public static string SessionId { get; private set; }
    public static bool IsOpen => writer != null;
    public static long ElapsedMs => clock != null ? clock.ElapsedMilliseconds : 0;

    public static string Directory
    {
        get
        {
#if UNITY_EDITOR
            return Path.GetFullPath(Path.Combine(Application.dataPath, "..", "SessionLogs"));
#else
            return Path.Combine(Application.persistentDataPath, "SessionLogs");
#endif
        }
    }

    public static void Begin(string scenarioName, string details)
    {
        End(null);
        try
        {
            System.IO.Directory.CreateDirectory(Directory);
            string who = GameSettings.ParticipantId;
            SessionId = $"voznja_{(who != "" ? who + "_" : "")}{DateTime.Now:yyyyMMdd_HHmmss}";
            FilePath = Path.Combine(Directory, SessionId + ".csv");
            writer = new StreamWriter(FilePath, false, new UTF8Encoding(true)) { AutoFlush = true };
            writer.WriteLine("t_ms,sat,dogadaj,brzina_kmh,ogranicenje_kmh,put_m,detalji");
            clock = System.Diagnostics.Stopwatch.StartNew();
            Debug.Log($"[Dnevnik] {FilePath}");
            Event("pocetak", 0f, 0, 0f, $"scenarij={scenarioName}; sesija={SessionId}; " +
                  $"ispitanik={(GameSettings.ParticipantId != "" ? GameSettings.ParticipantId : "-")}; {details}");
        }
        catch (Exception e)
        {
            Debug.LogWarning("[Dnevnik] ne mogu otvoriti datoteku: " + e.Message);
            writer = null;
        }
    }

    public static void Event(string name, float speedKmh, int limitKmh, float distanceM, string details = "")
    {
        if (writer == null) return;
        var inv = CultureInfo.InvariantCulture;
        string line = string.Join(",",
            ElapsedMs.ToString(inv),
            DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff", inv),
            name,
            speedKmh.ToString("0.0", inv),
            limitKmh > 0 ? limitKmh.ToString(inv) : "",
            distanceM.ToString("0.0", inv),
            Quote(details));
        try { writer.WriteLine(line); }
        catch (Exception e) { Debug.LogWarning("[Dnevnik] greška pri pisanju: " + e.Message); }
    }

    // Zatvori dnevnik (s događajem 'kraj' ako je zadan).
    public static void End(string finalDetails, float speedKmh = 0f, int limitKmh = 0, float distanceM = 0f)
    {
        if (writer == null) return;
        if (finalDetails != null) Event("kraj", speedKmh, limitKmh, distanceM, finalDetails);
        try { writer.Dispose(); } catch { }
        writer = null;
    }

    static string Quote(string s)
    {
        if (string.IsNullOrEmpty(s)) return "";
        return "\"" + s.Replace("\"", "\"\"") + "\"";
    }
}
