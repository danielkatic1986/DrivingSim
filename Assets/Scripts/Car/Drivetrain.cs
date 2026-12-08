using UnityEngine;

// Pogon auta igrača: motor s krivuljom okretnog momenta, automatski mjenjač sa 6 stupnjeva
// (točke promjene ovise o gasu, kickdown), hidrodinamički pretvarač pri polasku, kontrola
// proklizavanja i kočenje motorom. CarController ga zove u FixedUpdate i dobiva okretni
// moment na pogonskim kotačima; instrumenti i zvuk čitaju Rpm i GearLabel.
//
// Zadane vrijednosti odgovaraju osobnom autu srednje klase (~1.5 l turbo benzinac,
// 110 kW / 250 Nm): 0-100 km/h oko 8 s, najveća brzina ~200 km/h, 130 km/h u 6. ≈ 2900 o/min.
[System.Serializable]
public class Drivetrain
{
    [Header("Motor")]
    public float idleRpm = 850f;
    [Tooltip("Graničnik okretaja - iznad ovoga motor ne daje moment.")]
    public float redlineRpm = 6500f;
    [Tooltip("Krivulja okretnog momenta: parovi (o/min, Nm).")]
    public Vector2[] torqueCurve =
    {
        new Vector2(800f, 130f),
        new Vector2(1500f, 225f),
        new Vector2(2000f, 250f),
        new Vector2(3500f, 250f),
        new Vector2(4500f, 238f),
        new Vector2(5500f, 212f),
        new Vector2(6500f, 175f),
    };
    [Tooltip("Kočenje motorom (Nm na motoru) = a + b * o/min, kad je gas otpušten.")]
    public float engineBrakeBase = 15f;
    public float engineBrakePerRpm = 0.012f;

    [Header("Mjenjač")]
    public float[] gearRatios = { 3.60f, 2.19f, 1.41f, 1.12f, 0.92f, 0.78f };
    public float reverseRatio = 3.30f;
    public float finalDrive = 3.70f;
    [Range(0.5f, 1f)] public float efficiency = 0.9f;
    [Tooltip("Promjena u viši stupanj pri punom gasu (o/min).")]
    public float upshiftRpm = 5600f;
    [Tooltip("Promjena u viši stupanj pri laganom gasu / krstarenju (o/min).")]
    public float upshiftLightRpm = 2300f;
    [Tooltip("Promjena u niži stupanj pri punom gasu (kickdown, o/min).")]
    public float downshiftRpm = 3200f;
    [Tooltip("Promjena u niži stupanj bez gasa (o/min).")]
    public float downshiftLightRpm = 1300f;
    [Tooltip("Trajanje promjene stupnja (s) - moment je za to vrijeme smanjen.")]
    public float shiftTime = 0.3f;
    [Tooltip("Najmanji razmak između dvije promjene (s).")]
    public float minShiftInterval = 0.8f;

    [Header("Polazak i prianjanje")]
    [Tooltip("Pretvarač momenta: najveće povećanje momenta kad auto stoji.")]
    public float converterStallMultiplier = 1.8f;
    [Tooltip("Okretaji koje motor drži pri punom gasu dok auto još stoji (pretvarač).")]
    public float stallRpm = 2600f;
    [Tooltip("Kontrola proklizavanja: najveća vučna sila na pogonskim kotačima (N).")]
    public float maxTractionForce = 6000f;

    public float Rpm { get; private set; }
    public int Gear { get; private set; } = 1;          // 1..n, -1 = rikverc
    public string GearLabel => Gear < 0 ? "R" : Gear.ToString();
    public bool Shifting => Time.time < shiftEnd;

    float shiftThrottle, lastShift = -10f, shiftEnd;

    // Okretni moment motora (Nm) pri zadanim okretajima i punom gasu.
    public float EngineTorque(float rpm)
    {
        if (torqueCurve == null || torqueCurve.Length == 0) return 0f;
        if (rpm <= torqueCurve[0].x) return torqueCurve[0].y;
        for (int i = 1; i < torqueCurve.Length; i++)
        {
            if (rpm <= torqueCurve[i].x)
            {
                var a = torqueCurve[i - 1];
                var b = torqueCurve[i];
                return Mathf.Lerp(a.y, b.y, (rpm - a.x) / (b.x - a.x));
            }
        }
        return torqueCurve[torqueCurve.Length - 1].y;
    }

    float Ratio => (Gear < 0 ? reverseRatio : gearRatios[Mathf.Clamp(Gear, 1, gearRatios.Length) - 1]) * finalDrive;

    // Jedan korak fizike. forwardSpeed (m/s, + naprijed), throttle 0-1, reverse = vožnja unatrag.
    // Vraća ukupni pogonski moment na kotačima (Nm, predznak = smjer).
    public float Step(float forwardSpeed, float throttle, bool reverse, float wheelRadius, float dt)
    {
        float wheelRpm = Mathf.Abs(forwardSpeed) / (2f * Mathf.PI * wheelRadius) * 60f;

        if (reverse) Gear = -1;
        else
        {
            if (Gear < 0) Gear = 1;
            AutoShift(wheelRpm, throttle, forwardSpeed);
        }

        // Okretaji: iz brzine kotača; pri polasku pretvarač pusti motor do stallRpm.
        float coupled = wheelRpm * Ratio;
        float slipRpm = idleRpm + throttle * (stallRpm - idleRpm);
        float target = Mathf.Max(coupled, Gear == 1 || Gear < 0 ? slipRpm * Mathf.Clamp01(1f - Mathf.Abs(forwardSpeed) / 8f) : 0f, idleRpm);
        if (Shifting) target = Mathf.Lerp(Rpm, target, 0.5f);
        Rpm = Mathf.Lerp(Rpm, Mathf.Min(target, redlineRpm + 200f), 1f - Mathf.Exp(-12f * dt));

        if (throttle <= 0.01f) return 0f;

        float engine = EngineTorque(Rpm) * throttle;
        if (Rpm >= redlineRpm) engine = 0f;                        // graničnik

        // Pretvarač: puno povećanje momenta dok auto stoji, nestaje do ~25 km/h u 1.
        float converter = 1f;
        if (Gear == 1 || Gear < 0)
            converter = Mathf.Lerp(converterStallMultiplier, 1f, Mathf.Clamp01(coupled / stallRpm));

        float wheelTorque = engine * converter * Ratio * efficiency;
        if (Shifting) wheelTorque *= 0.3f;                          // prekid vuče pri promjeni

        // Kontrola proklizavanja: ograniči silu na kotačima.
        wheelTorque = Mathf.Min(wheelTorque, maxTractionForce * wheelRadius);
        return reverse ? -wheelTorque : wheelTorque;
    }

    // Kočenje motorom na kotačima (Nm) kad je gas otpušten.
    public float EngineBrakeTorque()
    {
        if (Gear < 0) return 0f;
        return (engineBrakeBase + engineBrakePerRpm * Rpm) * Ratio * efficiency;
    }

    void AutoShift(float wheelRpm, float throttle, float forwardSpeed)
    {
        // Izglađeni gas: kratko puštanje ne mijenja stupanj; nagli pritisak brzo reagira (kickdown).
        float rate = throttle > shiftThrottle ? 3f : 1.2f;
        shiftThrottle = Mathf.MoveTowards(shiftThrottle, throttle, rate * Time.fixedDeltaTime);
        if (forwardSpeed < 0.5f) { Gear = 1; return; }
        if (Shifting || Time.time - lastShift < minShiftInterval) return;

        float up = Mathf.Lerp(upshiftLightRpm, upshiftRpm, shiftThrottle);
        float down = Mathf.Lerp(downshiftLightRpm, downshiftRpm, shiftThrottle);
        float atGear = wheelRpm * gearRatios[Gear - 1] * finalDrive;

        if (atGear > up && Gear < gearRatios.Length &&
            wheelRpm * gearRatios[Gear] * finalDrive > down + 250f)          // ne odmah natrag
            ShiftTo(Gear + 1);
        else if (atGear < down && Gear > 1 &&
                 wheelRpm * gearRatios[Gear - 2] * finalDrive < up - 250f)
            ShiftTo(Gear - 1);
    }

    void ShiftTo(int g)
    {
        Gear = g;
        lastShift = Time.time;
        shiftEnd = Time.time + shiftTime;
    }

    public void Reset()
    {
        Gear = 1;
        Rpm = idleRpm;
        shiftThrottle = 0f;
    }
}
