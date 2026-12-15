using System;
using System.Collections;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using UnityEngine;
using UnityEngine.SceneManagement;

// Automatski test vraćanja auta na cestu. Pokreće se argumentom -testvracanje, ne treba voziti:
//
//   priprema: učita zahtjevni scenarij (gust promet) i teleportom "odveze" auto ~3 km
//             naprijed, tako da se cesta na početku rute (spawn) obriše - kao u dugoj vožnji;
//   1) tipka R, normalno traženje slobodne trake;
//   2) tipka R, nigdje nema 40 m slobodno (mora naći traku s 8 m ili bez obzira na promet);
//   3) tipka R, nigdje nema mjesta (kolona iza sudara);
//   4) auto propadne ispod ceste, nigdje nema mjesta (sigurnosna mreža).
//
// Prolaz: točno jedno vraćanje, ne na spawn, auto ostane na cesti (tlo ispod, ne pada),
// najviše 100 m od mjesta prije vraćanja. Greška od 15. 12. 2026.: auto vraćen na spawn
// bez ceste, pa je padao i bio vraćan u petlji.
//
// Rezultat: SessionLogs/test_vracanje.txt (+ snimke test_vracanje_N.png), zatim se igra zatvori.
// Napomena: test prolazi kroz pravi scenarij, pa u SessionLogs ostavi i dnevnik vožnje te
// redak "prekinuto" u mjerenja.csv - pokretati izvan službenog testiranja.
public class ResetTest : MonoBehaviour
{
    const string DrivingScene = "SampleScene";
    const float DriveAheadMeters = 3000f;
    const float MaxShiftMeters = 100f;
    const float TrialSpacingMeters = 30f;

    readonly StringBuilder report = new StringBuilder();
    CarController car;
    Rigidbody rb;
    HighwayGenerator hw;
    float startDistance;          // udaljenost na ruti od koje kreće svaki pokušaj
    int previousScenario = -1;    // izbor igrača, vraća se na kraju
    int failures, trials;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Init()
    {
        if (!Environment.GetCommandLineArgs().Contains("-testvracanje")) return;
        var go = new GameObject("ResetTest");
        DontDestroyOnLoad(go);
        go.AddComponent<ResetTest>();
    }

    // I kad test stane na pola (izlaz, Stop u Editoru), igra ostaje kakva je bila.
    void OnDestroy() => RestoreSettings();

    void RestoreSettings()
    {
        CarController.TestBlockedResetPasses = 0;
        if (previousScenario >= 0) ScenarioCatalog.SelectedIndex = previousScenario;
        previousScenario = -1;
    }

    IEnumerator Start()
    {
        previousScenario = ScenarioCatalog.SelectedIndex;
        int demanding = Mathf.Max(0, Array.FindIndex(ScenarioCatalog.All, s => s.id == "zahtjevni"));
        ScenarioCatalog.SelectedIndex = demanding;
        SceneManager.LoadScene(DrivingScene);

        float timeout = Time.realtimeSinceStartup + 60f;
        while (ScenarioManager.Active == null || ScenarioManager.Active.Current != ScenarioManager.State.Driving)
        {
            if (Time.realtimeSinceStartup > timeout) { Finish("scenarij se nije pokrenuo"); yield break; }
            yield return null;
        }

        car = FindObjectsByType<CarController>(FindObjectsSortMode.None).FirstOrDefault(c => c.acceptInput);
        hw = FindAnyObjectByType<HighwayGenerator>();
        rb = car != null ? car.GetComponent<Rigidbody>() : null;
        if (car == null || rb == null || hw == null) { Finish("nema auta ili generatora ceste"); yield break; }
        Line($"scenarij: {ScenarioCatalog.All[demanding].name}");

        // "Vožnja" naprijed teleportom, 50 m po kadru: generator gradi cestu ispred i briše iza.
        hw.TryGetRoutePosition(car.transform.position, out float d0, out _);
        for (float d = d0; d < d0 + DriveAheadMeters; d += 50f)
        {
            Place(d, 1);
            yield return null;
        }
        startDistance = d0 + DriveAheadMeters;
        Place(startDistance, 1);
        yield return new WaitForSeconds(1.5f);

        bool startHasRoad = hw.TryGetLanePointByDistance(hw.spawnPathIndex * hw.stepLength, 1, out Vector3 sp, out _) && Grounded(sp);
        Line($"auto ~{DriveAheadMeters / 1000f:0} km od početka; cesta na početku rute (spawn) postoji: {(startHasRoad ? "da" : "ne")}");

        yield return Trial("R, normalno", 0, false);
        yield return Trial("R, nigdje 40 m slobodno", 1, false);
        yield return Trial("R, nigdje nema mjesta", 2, false);
        yield return Trial("pad ispod ceste, nigdje nema mjesta", 2, true);

        Finish(failures == 0 ? $"PROLAZ ({trials}/{trials})" : $"PAD ({failures} od {trials} nije prošlo)");
    }

    IEnumerator Trial(string label, int blockedPasses, bool fall)
    {
        int no = ++trials;

        // Svaki pokušaj kreće s auta mirno na cesti, ~3 km od početka (neovisno o prethodnom).
        Place(startDistance + (no - 1) * TrialSpacingMeters, 1);
        yield return new WaitForSeconds(1f);
        hw.TryGetRoutePosition(car.transform.position, out float dBefore, out _);
        float roadY = car.transform.position.y;

        CarController.TestBlockedResetPasses = blockedPasses;
        int resetsBefore = car.ResetCount;
        if (fall) Move(car.transform.position + Vector3.down * 60f, car.transform.rotation);   // ispod sigurnosne mreže (-30 m)
        else car.ResetVehicle();

        // Promatranje 4 s: petlja bi se vidjela kao više vraćanja ili pad.
        float minY = float.MaxValue;
        for (float t = 0f; t < 4f; t += Time.deltaTime)
        {
            if (t > 0.5f) minY = Mathf.Min(minY, car.transform.position.y);
            yield return null;
        }
        CarController.TestBlockedResetPasses = 0;

        int resets = car.ResetCount - resetsBefore;
        string mode = car.LastResetMode;
        hw.TryGetRoutePosition(car.transform.position, out float dAfter, out float lateral);
        bool grounded = Grounded(car.transform.position);
        bool notFalling = minY > roadY - 3f;
        float shift = dAfter - dBefore;
        bool ok = resets == 1 && !mode.StartsWith("spawn") && grounded && notFalling && Mathf.Abs(shift) <= MaxShiftMeters;
        if (!ok) failures++;

        string shot = $"test_vracanje_{no}.png";
        ScreenCapture.CaptureScreenshot(Path.Combine(SessionLog.Directory, shot));
        Line(string.Format(CultureInfo.InvariantCulture,
            "{0}) {1}: {2} | način: {3} | vraćanja {4} | pomak po ruti {5:0} m | bočno {6:0.0} m | tlo ispod {7} | pada {8} | snimka {9}",
            no, label, ok ? "PROLAZ" : "PAD", mode, resets, shift, lateral, grounded ? "da" : "ne", notFalling ? "ne" : "da", shot));
        yield return null;
    }

    // Auto na sredinu trake na zadanoj udaljenosti od početka rute, bez brzine.
    void Place(float distance, int lane)
    {
        if (!hw.TryGetLanePointByDistance(distance, lane, out Vector3 p, out float heading)) return;
        Move(p + Vector3.up * 0.6f, Quaternion.Euler(0f, heading * Mathf.Rad2Deg, 0f));
    }

    void Move(Vector3 pos, Quaternion rot)
    {
        rb.linearVelocity = Vector3.zero;
        rb.angularVelocity = Vector3.zero;
        car.transform.SetPositionAndRotation(pos, rot);
        rb.position = pos;
        rb.rotation = rot;
    }

    // Ima li tla (ceste) do 3 m ispod točke, ne računajući sam auto.
    bool Grounded(Vector3 p)
    {
        foreach (var h in Physics.RaycastAll(p + Vector3.up * 2f, Vector3.down, 5f, ~0, QueryTriggerInteraction.Ignore))
            if (h.collider != null && (car == null || !h.collider.transform.IsChildOf(car.transform))) return true;
        return false;
    }

    void Line(string s)
    {
        report.AppendLine(s);
        Debug.Log("[Vracanje] " + s);
    }

    void Finish(string result)
    {
        RestoreSettings();
        Line("rezultat: " + result);
        string file = Path.Combine(SessionLog.Directory, "test_vracanje.txt");
        try
        {
            Directory.CreateDirectory(SessionLog.Directory);
            File.WriteAllText(file, $"Test vraćanja na cestu - {DateTime.Now:dd.MM.yyyy. HH:mm}\n" + report);
        }
        catch (Exception e) { Debug.LogWarning("[Vracanje] zapis nije uspio: " + e.Message); }
        StartCoroutine(QuitSoon());
    }

    IEnumerator QuitSoon()
    {
        yield return new WaitForSeconds(1f);   // da se zadnja snimka stigne zapisati
        Application.Quit();
    }
}
