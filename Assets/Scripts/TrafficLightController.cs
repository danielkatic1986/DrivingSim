using UnityEngine;

// Upravlja svim semaforima na jednom raskrižju - dvije faze (sjever-jug i istok-zapad)
// se izmjenjuju tako da nikad obje ne budu zelene/žute istovremeno. Kad je jedan smjer
// zelen (ili žut prije gašenja), suprotni smjer je uvijek crven.
public class TrafficLightController : MonoBehaviour
{
    [Tooltip("Semafori koji čuvaju sjeverno-južni smjer (prazno ako pločica nema taj krak).")]
    public TrafficLight[] northSouth = new TrafficLight[0];

    [Tooltip("Semafori koji čuvaju istočno-zapadni smjer (prazno ako pločica nema taj krak).")]
    public TrafficLight[] eastWest = new TrafficLight[0];

    public float greenDuration = 5f;
    public float yellowDuration = 1.5f;

    enum Phase { NsGreen, NsYellow, EwGreen, EwYellow }
    Phase phase = Phase.NsGreen;
    float timer;

    void Start()
    {
        ApplyPhase();
    }

    void Update()
    {
        timer += Time.deltaTime;
        bool isYellow = (phase == Phase.NsYellow || phase == Phase.EwYellow);
        float duration = isYellow ? yellowDuration : greenDuration;
        if (timer < duration) return;

        timer = 0f;
        switch (phase)
        {
            case Phase.NsGreen: phase = Phase.NsYellow; break;
            case Phase.NsYellow: phase = Phase.EwGreen; break;
            case Phase.EwGreen: phase = Phase.EwYellow; break;
            default: phase = Phase.NsGreen; break;
        }
        ApplyPhase();
    }

    void ApplyPhase()
    {
        TrafficLightState ns = TrafficLightState.Red;
        TrafficLightState ew = TrafficLightState.Red;
        switch (phase)
        {
            case Phase.NsGreen: ns = TrafficLightState.Green; ew = TrafficLightState.Red; break;
            case Phase.NsYellow: ns = TrafficLightState.Yellow; ew = TrafficLightState.Red; break;
            case Phase.EwGreen: ns = TrafficLightState.Red; ew = TrafficLightState.Green; break;
            case Phase.EwYellow: ns = TrafficLightState.Red; ew = TrafficLightState.Yellow; break;
        }

        for (int i = 0; i < northSouth.Length; i++)
            if (northSouth[i] != null) northSouth[i].SetState(ns);
        for (int i = 0; i < eastWest.Length; i++)
            if (eastWest[i] != null) eastWest[i].SetState(ew);
    }
}
