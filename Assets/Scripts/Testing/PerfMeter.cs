using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Profiling;
using UnityEngine.SceneManagement;

// Mjerenja za tehničko testiranje (MIPRO, list "Mjerenja"). Dodaje se sama, ne treba je stavljati u scenu.
//
//   1) Svaka vožnja: prosječni FPS, vrijeme generiranja ceste, memorija i broj pogrešaka.
//   2) F8 u glavnom izborniku (ili argument -testceste): automatski test 30 različitih cesta
//      i 5 ponavljanja s istim seedom. Traje nekoliko minuta, ne treba voziti.
//
// Rezultat: SessionLogs/mjerenja.csv (do dnevnika vožnje), jedan redak po pokušaju.
// Prvih 11 stupaca je istim redom kao list "Mjerenja" u Excelu. Odvojeno s ";", decimalni zarez.
//
// Vrijeme generiranja = trajanje HighwayGenerator.Update() u kadrovima u kojima je nastao
// barem jedan komad ceste (125 m). Mjeri se rad procesora, bez iscrtavanja na grafičkoj kartici.
// Zato ova skripta isključi generator i sama ga poziva jednom po kadru - ponašanje je isto.
public class PerfMeter : MonoBehaviour
{
    const string DrivingScene = "SampleScene";
    static readonly NumberFormatInfo Hr = new NumberFormatInfo { NumberDecimalSeparator = "," };

    HighwayGenerator gen;
    Action genUpdate;
    ScenarioManager scenario;
    readonly Stopwatch watch = new Stopwatch();
    readonly List<float> chunkMs = new List<float>();   // bez početnog generiranja
    readonly List<float> frames = new List<float>();    // trajanje kadrova u vožnji (s)
    float initialMs;
    bool firstUpdate, measuring, skipFrame, testing;
    int errors;
    long memStart;
    string status, driveInfo;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    static void Init()
    {
        var go = new GameObject("PerfMeter");
        DontDestroyOnLoad(go);
        go.AddComponent<PerfMeter>();
    }

    void OnEnable()
    {
        SceneManager.sceneLoaded += OnSceneLoaded;
        SceneManager.sceneUnloaded += OnSceneUnloaded;
        Application.logMessageReceived += OnLog;
    }

    void OnDisable()
    {
        SceneManager.sceneLoaded -= OnSceneLoaded;
        SceneManager.sceneUnloaded -= OnSceneUnloaded;
        Application.logMessageReceived -= OnLog;
    }

    void Start()
    {
        if (Environment.GetCommandLineArgs().Contains("-testceste")) StartCoroutine(RoadTest(true));
    }

    void OnLog(string msg, string stack, LogType type)
    {
        if (type != LogType.Log && type != LogType.Warning) errors++;
    }

    // Nakon povratka u prozor prvi kadar traje koliko i odsutnost - ne računa se.
    void OnApplicationFocus(bool focused) { if (focused) skipFrame = true; }

    void OnApplicationQuit() => SaveDrive("prekinuto");

    // ------------------------------------------------------------------
    // 1) Mjerenje tijekom vožnje
    // ------------------------------------------------------------------
    void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        if (testing || mode != LoadSceneMode.Single) return;
        SaveDrive("prekinuto");   // prethodna vožnja, ako nije završena (Ponovi, izlaz u izbornik)
        chunkMs.Clear();
        frames.Clear();
        errors = 0;
        firstUpdate = true;
        measuring = false;
        scenario = null;
        gen = scene.name == DrivingScene ? FindAnyObjectByType<HighwayGenerator>() : null;
        if (gen != null && gen.enabled) TakeOver(gen);
        else gen = null;
    }

    void OnSceneUnloaded(Scene scene) => SaveDrive("prekinuto");

    void TakeOver(HighwayGenerator g)
    {
        var m = typeof(HighwayGenerator).GetMethod("Update", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
        if (m == null) { gen = null; return; }
        genUpdate = (Action)m.CreateDelegate(typeof(Action), g);
        g.enabled = false;
    }

    // Jedan korak generatora: vraća trajanje u ms, a built = koliko je komada ceste nastalo.
    float StepGenerator(out int built)
    {
        int before = gen.transform.childCount;
        watch.Restart();
        genUpdate();
        watch.Stop();
        built = gen.transform.childCount - before;   // Destroy djeluje tek na kraju kadra
        return (float)watch.Elapsed.TotalMilliseconds;
    }

    void Update()
    {
        if (testing) return;
        var kb = Keyboard.current;
        if (kb != null && kb.f8Key.wasPressedThisFrame && SceneManager.GetActiveScene().name != DrivingScene)
        {
            StartCoroutine(RoadTest(false));
            return;
        }
        if (gen == null) return;

        float ms = StepGenerator(out int built);
        if (firstUpdate) { initialMs = ms; firstUpdate = false; }
        else if (built > 0) chunkMs.Add(ms / built);

        if (scenario == null)
        {
            scenario = ScenarioManager.Active;
            if (scenario != null) scenario.ScenarioFinished += () => SaveDrive("dovršeno");
        }
        if (scenario == null || scenario.Current != ScenarioManager.State.Driving) return;
        if (!measuring)
        {
            measuring = true;
            var d = scenario.Definition;   // zapamti odmah: pri prekidu scena više ne postoji
            driveInfo = $"{(d != null ? d.id : "?")}, {GameSettings.DayLabel(GameSettings.Day)}, {GameSettings.WeatherLabel(GameSettings.Weather)}, seed {gen.RoadSeed}";
            memStart = Profiler.GetTotalAllocatedMemoryLong();
            return;
        }
        if (Time.timeScale == 0f || skipFrame) { skipFrame = false; return; }   // pauza se ne računa
        frames.Add(Time.unscaledDeltaTime);
    }

    void SaveDrive(string result)
    {
        if (!measuring || frames.Count == 0) return;
        measuring = false;
        float total = frames.Sum();
        // "1 % najlošijih" = prosječni FPS najsporijih 1 % kadrova (trzanje).
        int n = Mathf.Max(1, frames.Count / 100);
        float worst = n / frames.OrderByDescending(x => x).Take(n).Sum();
        WriteRow("vožnja", 1, driveInfo,
            F(initialMs), F(total / 60f), F(frames.Count / total), result,
            errors > 0 ? $"pogrešaka u logu: {errors}" : "",
            F(worst), chunkMs.Count, F(chunkMs.Count > 0 ? chunkMs.Average() : 0f), F(chunkMs.Count > 0 ? chunkMs.Max() : 0f),
            $"{memStart >> 20} -> {Profiler.GetTotalAllocatedMemoryLong() >> 20}", "");
    }

    // ------------------------------------------------------------------
    // 2) Automatski test cesta
    // ------------------------------------------------------------------
    IEnumerator RoadTest(bool quitAfter)
    {
        const float km = 10f, step = 100f;
        testing = true;
        status = "Test cesta: priprema...";
        yield return SceneManager.LoadSceneAsync(DrivingScene);

        // Ostaje samo generator: sve ostalo u sceni se gasi.
        var original = FindAnyObjectByType<HighwayGenerator>();
        original.gameObject.SetActive(false);
        Quiet();
        yield return null;
        Quiet();
        new GameObject("TestCamera").AddComponent<Camera>();
        var viewer = new GameObject("TestViewer").transform;

        // 3 gustoće zavoja x 10 seedova, pa 5 ponavljanja zahtjevnog scenarija (seed 202).
        var runs = new List<(string name, int seed, float turn)>();
        for (int s = 1; s <= 10; s++)
        {
            runs.Add(("standardni zavoji", s, 0.015f));
            runs.Add(("česti zavoji", s + 10, 0.03f));
            runs.Add(("rijetki zavoji", s + 20, 0.006f));
        }
        for (int i = 0; i < 5; i++) runs.Add(("ponavljanje, česti zavoji", 202, 0.03f));

        var def = ScenarioCatalog.Current;
        int oldSeed = def.roadSeed;
        float oldTurn = def.turnChance;

        for (int r = 0; r < runs.Count; r++)
        {
            var run = runs[r];
            status = $"Test cesta: {r + 1} / {runs.Count}";
            errors = 0;
            chunkMs.Clear();
            def.roadSeed = run.seed;
            def.turnChance = run.turn;

            var go = Instantiate(original.gameObject);
            for (int c = go.transform.childCount - 1; c >= 0; c--)   // komadi koje je izvornik već izgradio
                if (go.transform.GetChild(c).name.StartsWith("HighwayChunk_"))
                    DestroyImmediate(go.transform.GetChild(c).gameObject);
            foreach (var wfc in go.GetComponents<WFCTileGenerator>()) DestroyImmediate(wfc);
            gen = go.GetComponent<HighwayGenerator>();
            gen.enabled = false;
            gen.useScenarioSeed = true;
            gen.viewer = viewer;
            genUpdate = null;
            var awake = Stopwatch.StartNew();
            go.SetActive(true);            // Awake: početak putanje
            awake.Stop();
            TakeOver(gen);
            viewer.position = gen.SpawnPoint;
            initialMs = (float)awake.Elapsed.TotalMilliseconds + StepGenerator(out _);

            int holes = 0;
            for (float dist = step; dist <= km * 1000f; dist += step)
            {
                yield return null;
                if (!gen.TryGetLanePointByDistance(dist, 1, out Vector3 p, out _)) { holes++; continue; }
                viewer.position = p;
                float ms = StepGenerator(out int built);
                if (built > 0) chunkMs.Add(ms / built);
                var chunk = gen.transform.Find("HighwayChunk_" + Mathf.FloorToInt(dist / gen.chunkLength));
                if (chunk == null || chunk.Find("Road") == null) holes++;
            }

            string problems = CheckPath(gen, km * 1000f, out uint hash);
            if (holes > 0) problems += $"rupa u cesti: {holes}; ";
            if (errors > 0) problems += $"pogrešaka u logu: {errors}; ";
            WriteRow(run.name.StartsWith("ponavljanje") ? "ponovljivost ceste" : "generiranje ceste", 1,
                $"{run.name}, seed {run.seed}, {km:0} km", F(initialMs), "", "",
                problems == "" ? "OK" : "PROBLEM", problems, "", chunkMs.Count,
                F(chunkMs.Count > 0 ? chunkMs.Average() : 0f), F(chunkMs.Count > 0 ? chunkMs.Max() : 0f), "", hash.ToString("X8"));

            Destroy(go);
            gen = null;
            yield return null;
            yield return Resources.UnloadUnusedAssets();
        }

        def.roadSeed = oldSeed;
        def.turnChance = oldTurn;
        status = null;
        testing = false;
        UnityEngine.Debug.Log("[Mjerenje] test cesta gotov: " + FilePath);
        if (quitAfter) Application.Quit();
        else SceneManager.LoadScene("MainMenu");
    }

    static void Quiet()
    {
        foreach (var root in SceneManager.GetActiveScene().GetRootGameObjects()) root.SetActive(false);
    }

    // Spojevi (korak 5 m, zaokret najviše turnStep) i presijecanje ceste same sa sobom.
    // Otisak (hash) je jednak samo ako je cijela putanja jednaka (na 10 cm).
    static string CheckPath(HighwayGenerator g, float meters, out uint hash)
    {
        int n = Mathf.Min(Mathf.RoundToInt(Mathf.Min(meters, g.PathLength - 10f) / g.stepLength), 100000);
        var pts = new Vector3[n];
        var heads = new float[n];
        for (int i = 0; i < n; i++) g.TryGetPathPoint(i, 0f, out pts[i], out heads[i]);

        hash = 2166136261;
        int joints = 0, cross = 0;
        float clear = 2f * (g.guardrailOffset + 1f);
        int gap = Mathf.CeilToInt(300f / g.stepLength);
        for (int i = 0; i < n; i++)
        {
            Vector3 q = pts[i] - pts[0];
            hash = (hash ^ (uint)Mathf.RoundToInt(q.x * 10f)) * 16777619;
            hash = (hash ^ (uint)Mathf.RoundToInt(q.z * 10f)) * 16777619;
            if (i > 0 && (Mathf.Abs(Vector3.Distance(pts[i], pts[i - 1]) - g.stepLength) > 0.05f ||
                          Mathf.Abs(Mathf.DeltaAngle(heads[i] * Mathf.Rad2Deg, heads[i - 1] * Mathf.Rad2Deg)) > g.turnStep + 0.05f))
                joints++;
            for (int j = i + gap; j < n; j++)
                if ((pts[i] - pts[j]).sqrMagnitude < clear * clear) { cross++; break; }
        }
        return (joints > 0 ? $"loših spojeva: {joints}; " : "") + (cross > 0 ? $"cesta se presijeca ({cross} točaka); " : "");
    }

    void OnGUI()
    {
        if (status != null) GUI.Label(new Rect(20, 20, 600, 40), status + "   (ne diraj ništa)");
    }

    // ------------------------------------------------------------------
    // CSV
    // ------------------------------------------------------------------
    static string FilePath => Path.Combine(SessionLog.Directory, "mjerenja.csv");
    static string F(float v) => v.ToString("0.0", Hr);

    static void WriteRow(params object[] v)
    {
        try
        {
            Directory.CreateDirectory(SessionLog.Directory);
            bool isNew = !File.Exists(FilePath);
            using (var w = new StreamWriter(FilePath, true, new UTF8Encoding(isNew)))
            {
                if (isNew)
                    w.WriteLine("Datum;Što se testira;Broj pokušaja;Scenarij / postavke;Vrijeme generiranja - početno (ms);" +
                                "Trajanje vožnje (min);Prosječni FPS;Rezultat provjere;Problemi;Verzija;Računalo;" +
                                "FPS najsporijih 1 %;Komada ceste;Prosjek po komadu (ms);Najsporiji komad (ms);" +
                                "Memorija početak -> kraj (MB);Otisak ceste;Rezolucija;Kvaliteta;VSync i ograničenje FPS-a;Grafička kartica;Procesor");
                // v: što, pokušaja, postavke, ms, min, fps, rezultat, problemi | fps1, komada, prosjek, max, mem, otisak
                var cols = new List<object> { DateTime.Now.ToString("d.M.yyyy. HH:mm", CultureInfo.InvariantCulture) };
                cols.AddRange(v.Take(8));
                cols.Add(Application.version + (Application.isEditor ? " (Editor)" : ""));
                cols.Add(SystemInfo.operatingSystem);
                cols.AddRange(v.Skip(8));
                cols.Add($"{Screen.width}x{Screen.height}");
                cols.Add(QualitySettings.names[QualitySettings.GetQualityLevel()]);
                cols.Add($"{QualitySettings.vSyncCount}, ograničenje {(Application.targetFrameRate > 0 ? Application.targetFrameRate.ToString() : "nema")}");
                cols.Add(SystemInfo.graphicsDeviceName);
                cols.Add(SystemInfo.processorType);
                w.WriteLine(string.Join(";", cols.Select(c => (c ?? "").ToString().Replace(';', ',').TrimEnd(' ', ','))));
            }
        }
        catch (Exception e) { UnityEngine.Debug.LogWarning("[Mjerenje] ne mogu zapisati: " + e.Message); }
    }
}
