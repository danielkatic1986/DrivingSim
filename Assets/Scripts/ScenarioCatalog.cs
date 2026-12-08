using System.Collections.Generic;
using UnityEngine;

// Vrste kritičnih događaja (CriticalEventManager).
public enum CriticalEventType
{
    SuddenBrake,   // vozilo ispred naglo koči
    CutIn,         // vozilo iz susjedne trake ulazi ispred igrača
    Obstacle,      // prepreka (izgubljeni teret) se pojavi u traci igrača
    TunnelClosure, // nesreća u tunelu: semafor na ulazu žuto -> crveno, čekanje, zeleno
}

// Jedan istraživački scenarij: trajanje, promet, izgled ceste (seed) i raspored
// kritičnih događaja. Isti scenarij = ista cesta, ista gustoća i seed prometa i isti događaji
// na istim udaljenostima, pa se vožnje mogu uspoređivati između ispitanika. Raspored ostalih
// vozila u prometu ipak ovisi i o tome kako igrač vozi (vrijeme pojave), pa nije potpuno isti.
[System.Serializable]
public class ScenarioDefinition
{
    public string id;               // kratka oznaka za dnevnik (trening, zahtjevni, monotoni)
    public string name;             // naslov na ekranu
    [TextArea] public string description;
    public float durationMinutes = 15f;
    [Tooltip("Vođeni zadaci za upoznavanje s kontrolama na početku (TrainingGuide).")]
    public bool guidedTraining;

    [Header("Cesta i promet")]
    public int roadSeed = 1;        // seed putanje (zavoji, tuneli)
    [Tooltip("Vjerojatnost početka zavoja po koraku (0 = vrijednost iz HighwayGeneratora).")]
    public float turnChance;
    public TrafficLevel traffic = TrafficLevel.Low;
    public int trafficSeed = 20261;

    [Header("Kritični događaji")]
    [Tooltip("Prvi događaj nakon toliko prijeđenih km (0 = bez događaja).")]
    public float firstEventKm;
    [Tooltip("Razmak između događaja (km), slučajno iz raspona - ovisi samo o seedu.")]
    public Vector2 eventSpacingKm = new Vector2(2f, 3f);
    public int maxEvents;
    public int eventSeed = 1;

    // Raspored događaja: udaljenost (m od početka vožnje) i vrsta. Vrste se izmjenjuju
    // nasumičnim redoslijedom, ali tako da se u svakoj četvorci pojave sve četiri.
    public List<(float meters, CriticalEventType type)> BuildEventSchedule()
    {
        var list = new List<(float, CriticalEventType)>();
        if (maxEvents <= 0 || firstEventKm <= 0f) return list;

        var rng = new System.Random(eventSeed);
        var bag = new List<CriticalEventType>();
        float km = firstEventKm;
        for (int i = 0; i < maxEvents; i++)
        {
            if (bag.Count == 0)
            {
                bag.Add(CriticalEventType.SuddenBrake);
                bag.Add(CriticalEventType.CutIn);
                bag.Add(CriticalEventType.Obstacle);
                bag.Add(CriticalEventType.TunnelClosure);
                for (int k = bag.Count - 1; k > 0; k--)          // Fisher-Yates
                {
                    int j = rng.Next(k + 1);
                    (bag[k], bag[j]) = (bag[j], bag[k]);
                }
            }
            list.Add((km * 1000f, bag[0]));
            bag.RemoveAt(0);
            km += eventSpacingKm.x + (float)rng.NextDouble() * (eventSpacingKm.y - eventSpacingKm.x);
        }
        return list;
    }
}

// Popis scenarija i odabrani scenarij (pamti se u PlayerPrefs). Bira se u glavnom
// izborniku (Vozi); HighwayGenerator, TrafficManager i ScenarioManager ga čitaju na
// početku scene.
public static class ScenarioCatalog
{
    const string Key = "Settings.Scenario";

    public static readonly ScenarioDefinition[] All =
    {
        new ScenarioDefinition
        {
            id = "trening",
            name = "Trening",
            description = "Upoznaj se s autom i kontrolama.\nIgra te vodi kroz zadatke, a zatim slobodno voziš.",
            durationMinutes = 5f,
            guidedTraining = true,
            roadSeed = 101,
            traffic = TrafficLevel.Low,
            trafficSeed = 1101,
            maxEvents = 0,
        },
        new ScenarioDefinition
        {
            id = "zahtjevni",
            name = "Zahtjevna vožnja",
            description = "Gust promet i više zavoja.\nBudi pažljiv - promet zna biti nepredvidiv.",
            durationMinutes = 12f,
            roadSeed = 202,
            turnChance = 0.03f,
            traffic = TrafficLevel.High,
            trafficSeed = 2202,
            firstEventKm = 1.2f,
            eventSpacingKm = new Vector2(1.6f, 2.6f),
            maxEvents = 8,
            eventSeed = 2203,
        },
        new ScenarioDefinition
        {
            id = "monotoni",
            name = "Monotona vožnja",
            description = "Duga autocesta i slab promet.\nVozi mirno do kraja scenarija.",
            durationMinutes = 25f,
            roadSeed = 303,
            turnChance = 0.006f,
            traffic = TrafficLevel.Low,
            trafficSeed = 3303,
            firstEventKm = 10f,
            eventSpacingKm = new Vector2(8f, 10f),
            maxEvents = 4,
            eventSeed = 3304,
        },
    };

    public static int SelectedIndex
    {
        get => Mathf.Clamp(PlayerPrefs.GetInt(Key, 0), 0, All.Length - 1);
        set
        {
            PlayerPrefs.SetInt(Key, Mathf.Clamp(value, 0, All.Length - 1));
            PlayerPrefs.Save();
        }
    }

    public static ScenarioDefinition Current => All[SelectedIndex];

    public static string TrafficLabel(TrafficLevel level)
    {
        switch (level)
        {
            case TrafficLevel.Off: return "bez prometa";
            case TrafficLevel.Low: return "slab promet";
            case TrafficLevel.Medium: return "srednji promet";
            default: return "gust promet";
        }
    }
}
