using UnityEngine;

// Doba dana za vožnju (bira se prije vožnje: Vozi > scenarij > Uvjeti vožnje).
public enum DayMode
{
    Day,    // podne, vrijeme stoji
    Night,  // noć, vrijeme stoji
    Cycle,  // vrijeme teče od početnog sata scene (sumrak -> noć)
}

// Vremenski uvjeti (bira se prije vožnje: Vozi > scenarij > Uvjeti vožnje).
public enum WeatherMode
{
    Clear,  // vedro
    Fog,    // magla - vidljivost ~150 m
}

// Postavke igre koje se pamte između pokretanja (PlayerPrefs).
public static class GameSettings
{
    const string DayKey = "Settings.DayMode";
    const string WeatherKey = "Settings.Weather";

    // Magla: od FogStart (m) počinje, na FogEnd je potpuna (vidljivost ~150 m).
    public const float FogStart = 10f;
    public const float FogEnd = 170f;

    public static WeatherMode Weather
    {
        get => (WeatherMode)Mathf.Clamp(PlayerPrefs.GetInt(WeatherKey, (int)WeatherMode.Clear), 0, 1);
        set
        {
            PlayerPrefs.SetInt(WeatherKey, (int)value);
            PlayerPrefs.Save();
        }
    }

    public static string WeatherLabel(WeatherMode m) => m == WeatherMode.Fog ? "Magla" : "Vedro";

    public const float DayHour = 12f;
    public const float NightHour = 23.5f;

    public static DayMode Day
    {
        get => (DayMode)Mathf.Clamp(PlayerPrefs.GetInt(DayKey, (int)DayMode.Day), 0, 2);
        set
        {
            PlayerPrefs.SetInt(DayKey, (int)value);
            PlayerPrefs.Save();
        }
    }

    public static string DayLabel(DayMode m)
    {
        switch (m)
        {
            case DayMode.Day: return "Dan";
            case DayMode.Night: return "Noć";
            default: return "Izmjena";   // dan i noć se izmjenjuju
        }
    }

    // Vidljivost (linearna magla): u sceni je bila 60-150 m, pa je već na 150 m sve bijelo.
    // Cesta se gradi do ~viewDistance ispred auta, pa magla tek tamo sakrije njen kraj.
    public static void ApplyVisibility(float viewDistance)
    {
        RenderSettings.fog = true;
        RenderSettings.fogMode = FogMode.Linear;
        if (Weather == WeatherMode.Fog)
        {
            RenderSettings.fogStartDistance = FogStart;
            RenderSettings.fogEndDistance = Mathf.Min(FogEnd, viewDistance * 0.98f);
        }
        else
        {
            RenderSettings.fogStartDistance = viewDistance * 0.45f;
            RenderSettings.fogEndDistance = viewDistance * 0.98f;
        }
        Debug.Log($"[Vrijeme] {WeatherLabel(Weather)} - magla {RenderSettings.fogStartDistance:0}-{RenderSettings.fogEndDistance:0} m");
    }

    // Postavi doba dana u sceni prema postavci (zove ScenarioManager na početku vožnje).
    public static void ApplyTimeOfDay()
    {
        var tod = Object.FindAnyObjectByType<TimeOfDay>();
        if (tod == null) return;
        switch (Day)
        {
            case DayMode.Day:
                tod.SetHour(DayHour);
                tod.frozen = true;
                break;
            case DayMode.Night:
                tod.SetHour(NightHour);
                tod.frozen = true;
                break;
            default:
                tod.SetHour(tod.SceneStartHour);
                tod.frozen = false;
                break;
        }
        Debug.Log($"[Doba dana] {DayLabel(Day)} - {tod.SceneStartHour:0.#} h u sceni, sad {tod.CurrentHour:0.#} h, vrijeme {(tod.frozen ? "stoji" : "teče")}");
    }
}
