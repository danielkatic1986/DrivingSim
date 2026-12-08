using UnityEngine;

// Svjetlo kabine prema dobu dana: noću slabo (stropna lampica), danju jače - zamjena za
// svjetlo neba koje ulazi kroz prozore (krov i stupovi bacaju sjenu na sunce, pa bi
// unutrašnjost danju bila skoro crna). Djeluje samo na sloj kabine (Cockpit.CabinRenderingLayer).
[RequireComponent(typeof(Light))]
public class CabinFillLight : MonoBehaviour
{
    public float nightIntensity = 0.14f;
    public float dayIntensity = 4f;
    public float dayRange = 6f;
    [Tooltip("Visina sunca (°) za punu dnevnu jačinu.")]
    public float fullDaySunElevation = 25f;

    Light lightComp;
    TimeOfDay tod;
    float nightRange;

    void Awake()
    {
        lightComp = GetComponent<Light>();
        nightRange = lightComp.range;
    }

    void Update()
    {
        if (tod == null) tod = FindAnyObjectByType<TimeOfDay>();
        float t = tod != null ? Mathf.InverseLerp(-4f, fullDaySunElevation, tod.SunElevation) : 1f;
        lightComp.intensity = Mathf.Lerp(nightIntensity, dayIntensity, t);
        lightComp.range = Mathf.Lerp(nightRange, dayRange, t);
        lightComp.color = Color.Lerp(new Color(1f, 0.95f, 0.88f), new Color(0.92f, 0.95f, 1f), t);
    }
}
