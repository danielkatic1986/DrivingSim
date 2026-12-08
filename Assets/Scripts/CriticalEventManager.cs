using System.Collections.Generic;
using System.Globalization;
using UnityEngine;
#if UNITY_EDITOR || DEVELOPMENT_BUILD
using UnityEngine.InputSystem;
#endif

// Kritični događaji tijekom vožnje (faza 3): situacije koje traže brzu reakciju vozača.
//   naglo_kocenje   - vozilo ispred u traci igrača naglo zakoči (stop svjetla)
//   ulazak_u_traku  - vozilo iz susjedne trake ulazi ispred igrača, sporije od njega
//   prepreka        - izgubljeni teret pojavi se u traci igrača (TTC ~ 4 s)
//   tunel_zatvoren  - nesreća u tunelu: semafor na ulazu žuto -> crveno (TTC do crte ~5.5 s),
//                     promet staje, nakon closureSeconds stajanja zeleno. Bilježi se je li
//                     igrač stao prije crte, prolaz na crveno i vrijeme polaska na zeleno.
//
// Raspored (na kojem km i koji događaj) dolazi iz scenarija (ScenarioDefinition) i
// ovisi samo o seedu - svaki ispitanik dobije iste događaje na istim mjestima.
// Događaj počne tek kad su uvjeti usporedivi: igrač vozi barem minPlayerSpeedKmh u
// svojoj traci i nije upravo imao sudar. Odgoda se upisuje u dnevnik.
//
// Za svaki događaj dnevnik (SessionLog) dobije:
//   kd_pocetak  - trenutak pojave (kočenje, početak ulaska u traku, pojava prepreke)
//   kd_reakcija - prva reakcija svake vrste: kocenje, gas_pusten, skretanje, truba (rt_ms;
//                 truba se bilježi posebno i ne ulazi u prvu reakciju)
//   kd_kraj     - sažetak: prva reakcija i njeno vrijeme, najmanji razmak i TTC, sudar
//   kd_preskocen - događaj se nije mogao pripremiti (razlog)
// Vrijeme reakcije = vrijeme igre (bez pauze) od pojave do prve promjene ulaza.
public class CriticalEventManager : MonoBehaviour
{
    [Header("Uvjeti za početak")]
    public float minPlayerSpeedKmh = 50f;
    [Tooltip("Koliko dugo (s) nakon sudara / vraćanja na cestu nema novog događaja.")]
    public float afterCrashDelay = 8f;
    [Tooltip("Ako se događaj ne može pripremiti u ovom vremenu (s), preskače se.")]
    public float setupTimeout = 60f;
    [Tooltip("Koliko dugo (s) nakon pojave se prate reakcije.")]
    public float reactionWindow = 10f;
    [Tooltip("Najmanji razmak (s) između kraja jednog i početka sljedećeg događaja.")]
    public float minSecondsBetween = 20f;
    float lastEventEnd = -100f;

    [Header("Reakcije (pragovi ulaza)")]
    public float brakeThreshold = 0.15f;
    public float throttleReleaseDelta = 0.25f;
    public float steerDelta = 0.15f;

    [Header("Naglo kočenje")]
    public float brakeDecel = 7.5f;
    public float brakeToKmh = 30f;
    public float brakeHoldSeconds = 3f;

    [Header("Ulazak u traku")]
    public float cutInSeconds = 2f;
    [Tooltip("Koliko je vozilo koje ulazi sporije od igrača (km/h).")]
    public float cutInSlowerKmh = 20f;

    [Header("Tunel zatvoren")]
    [Tooltip("Semafor ide na žuto kad je igrač ovoliko sekundi (pri trenutnoj brzini) od crte.")]
    public float tunnelTtc = 5.5f;
    public float tunnelMinDistance = 130f;
    public float yellowSeconds = 3f;
    [Tooltip("Koliko dugo (s) tunel ostaje zatvoren nakon što igrač stane.")]
    public float closureSeconds = 40f;

    [Header("Prepreka")]
    [Tooltip("Prepreka se pojavi na udaljenosti = brzina × ovo vrijeme (s).")]
    public float obstacleTtc = 4f;
    public float obstacleMinDistance = 80f;

    // Rezultati (za zaslon s rezultatom i sažetak u dnevniku)
    public int Planned => schedule.Count;
    public int Triggered { get; private set; }
    public int Skipped { get; private set; }
    public int Reacted { get; private set; }
    public int EventCrashes { get; private set; }
    public float AverageReactionMs => Reacted > 0 ? reactionSumMs / Reacted : 0f;
    float reactionSumMs;

    const float PlayerHalfLength = 2.3f;

    enum Phase { Waiting, Setup, Active }
    Phase phase = Phase.Waiting;

    ScenarioManager scenario;
    CarController car;
    HighwayGenerator highway;
    List<(float meters, CriticalEventType type)> schedule = new List<(float, CriticalEventType)>();
    int next;

    // Igrač (svaki frame)
    float pDist, pLateral, pSpeed;   // put po ruti (m), bočni pomak (m), brzina (m/s)
    int pLane = -1;
    float lastIncidentTime = -100f;
    int seenCrashes, seenResets;

    // Trenutni događaj
    CriticalEventType type;
    int eventNo;
    float waitStart = -1f, setupStart, readyTime, laneMismatch;
    TrafficVehicle actor;
    int actorLane;
    int obstacleLane;
    float obstacleDist;
    readonly List<CriticalObstacle> obstacles = new List<CriticalObstacle>();

    // Pojava i reakcije
    float onsetTime;
    float onsetThrottle, onsetSteer, onsetSpeedKmh;
    float rtBrake, rtGas, rtSteer, rtHorn;
    float minGap, minTtc, minSpeedKmh;
    int crashesAtOnset;
    float holdUntil;
    bool released;

    TrafficManager Traffic => TrafficManager.Instance;

    public void Init(ScenarioManager scenarioManager, CarController playerCar, ScenarioDefinition def)
    {
        scenario = scenarioManager;
        car = playerCar;
        highway = FindAnyObjectByType<HighwayGenerator>();
        schedule = def != null ? def.BuildEventSchedule() : new List<(float, CriticalEventType)>();
        seenCrashes = car.CrashCount;
        seenResets = car.ResetCount;
        if (schedule.Count > 0)
        {
            var parts = new List<string>();
            foreach (var e in schedule) parts.Add($"{e.meters / 1000f:0.0} km {Label(e.type)}");
            Debug.Log("[Događaji] raspored: " + string.Join(", ", parts));
        }
    }

    // Raspored za dnevnik (pocetak): "1.2:prepreka|3.4:naglo_kocenje|..."
    public string ScheduleText()
    {
        var parts = new List<string>();
        foreach (var e in schedule)
            parts.Add((e.meters / 1000f).ToString("0.0", CultureInfo.InvariantCulture) + ":" + Label(e.type));
        return string.Join("|", parts);
    }

    public static string Label(CriticalEventType t)
    {
        switch (t)
        {
            case CriticalEventType.SuddenBrake: return "naglo_kocenje";
            case CriticalEventType.CutIn: return "ulazak_u_traku";
            case CriticalEventType.Obstacle: return "prepreka";
            default: return "tunel_zatvoren";
        }
    }

    void Update()
    {
        if (scenario == null || car == null || highway == null) return;
        if (Time.timeScale <= 0f) return;

        UpdatePlayer();
        CleanupObstacles();

        if (scenario.Current != ScenarioManager.State.Driving)
        {
            if (phase == Phase.Active) EndEvent("scenarij_zavrsen");
            else if (phase == Phase.Setup) Skip("scenarij_zavrsen");
            return;
        }

#if UNITY_EDITOR || DEVELOPMENT_BUILD
        // F5 (samo Editor / development build): sljedeći događaj odmah - za testiranje.
        if (Keyboard.current != null && Keyboard.current.f5Key.wasPressedThisFrame &&
            phase == Phase.Waiting && next < schedule.Count)
        {
            schedule[next] = (scenario.DistanceMeters, schedule[next].type);
            Debug.Log($"[Događaji] F5: {Label(schedule[next].type)} odmah");
        }
#endif

        switch (phase)
        {
            case Phase.Waiting: UpdateWaiting(); break;
            case Phase.Setup: UpdateSetup(); break;
            case Phase.Active: UpdateActive(); break;
        }
    }

    void UpdatePlayer()
    {
        pSpeed = car.SpeedKmh / 3.6f;
        if (highway.TryGetRoutePosition(car.transform.position, out float d, out float lat))
        {
            pDist = d;
            pLateral = lat;
            pLane = highway.LaneAtLateral(lat);
            if (pLane > 1) pLane = -1;                 // suprotni kolnik
        }
        if (car.CrashCount != seenCrashes || car.ResetCount != seenResets)
        {
            seenCrashes = car.CrashCount;
            seenResets = car.ResetCount;
            lastIncidentTime = Time.time;
        }
    }

    bool PlayerReady =>
        pLane >= 0 && car.SpeedKmh >= minPlayerSpeedKmh && Time.time - lastIncidentTime > afterCrashDelay &&
        !car.ControlsLocked;

    // ------------------------------------------------------------------
    // Čekanje na točku rasporeda
    // ------------------------------------------------------------------
    void UpdateWaiting()
    {
        if (next >= schedule.Count) return;
        if (scenario.DistanceMeters < schedule[next].meters) return;
        if (waitStart < 0f) waitStart = Time.time;
        if (!PlayerReady || Time.time - lastEventEnd < minSecondsBetween) return;

        type = schedule[next].type;
        eventNo = next + 1;
        next++;
        phase = Phase.Setup;
        setupStart = Time.time;
        readyTime = 0f;
        laneMismatch = 0f;
        actor = null;
        BeginSetup();
    }

    void BeginSetup()
    {
        switch (type)
        {
            case CriticalEventType.SuddenBrake:
                actor = FindVehicle(pLane, 20f, 70f, false);
                actorLane = pLane;
                break;
            case CriticalEventType.CutIn:
                actorLane = OtherLane(pLane);
                actor = FindVehicle(actorLane, 15f, 60f, true);
                break;
            case CriticalEventType.Obstacle:
                obstacleLane = pLane;
                if (Traffic != null)
                {
                    Traffic.Reserve(obstacleLane, pDist, pDist + 450f);
                    Traffic.ClearLane(obstacleLane, pDist + 5f, pDist + 450f, pDist);
                }
                break;
        }
        if (actor != null) actor.EventControlled = true;
    }

    static int OtherLane(int lane) => lane == 0 ? 1 : 0;

    // Postojeće vozilo u traci, ispred igrača, s razmakom u zadanom rasponu.
    TrafficVehicle FindVehicle(int lane, float minGap, float maxGap, bool carsOnly)
    {
        if (Traffic == null) return null;
        TrafficVehicle best = null;
        float bestGap = float.MaxValue;
        foreach (var v in Traffic.Vehicles)
        {
            if (v == null || v.Lane != lane || v.Direction < 0 || v.IsStunned || v.ChangingLane) continue;
            if (carsOnly && v.Length > 5.5f) continue;   // kamion / kombi ne "uskače"
            float gap = Gap(v);
            if (gap < minGap || gap > maxGap) continue;
            if (gap < bestGap) { bestGap = gap; best = v; }
        }
        return best;
    }

    // Razmak od nosa auta igrača do stražnjeg kraja vozila (m, po ruti).
    float Gap(TrafficVehicle v) => v.Distance - v.Length * 0.5f - pDist - PlayerHalfLength;

    // ------------------------------------------------------------------
    // Priprema (dovesti vozilo na pravo mjesto / isprazniti traku)
    // ------------------------------------------------------------------
    void UpdateSetup()
    {
        float timeout = type == CriticalEventType.TunnelClosure ? setupTimeout * 2.5f : setupTimeout;
        if (Time.time - setupStart > timeout) { Skip(type == CriticalEventType.TunnelClosure ? "nema_tunela" : "isteklo_vrijeme_pripreme"); return; }
        if (pLane < 0) { readyTime = 0f; return; }
        if (type == CriticalEventType.TunnelClosure) { SetupTunnel(); return; }

        if (type == CriticalEventType.Obstacle) { SetupObstacle(); return; }

        // Vozilo iz događaja: ako ga nema, stvori ga ~230 m ispred (izvan pogleda u gustom prometu).
        if (actor == null)
        {
            if (Traffic == null) { Skip("nema_prometa"); return; }
            if (type == CriticalEventType.CutIn) actorLane = OtherLane(pLane);
            else actorLane = pLane;
            foreach (float ahead in new[] { 230f, 260f, 200f, 290f })
            {
                actor = Traffic.SpawnEventVehicle(actorLane, pDist + ahead, Mathf.Max(15f, pSpeed - 3f));
                if (actor != null) break;
            }
            readyTime = 0f;
            return;
        }
        if (!actor) { Skip("vozilo_nestalo"); return; }

        float gap = Gap(actor);
        if (gap < -3f) { Skip("igrac_pretekao_vozilo"); return; }

        bool cutIn = type == CriticalEventType.CutIn;
        float targetGap = cutIn ? Mathf.Clamp(pSpeed * 0.6f, 10f, 22f) : Mathf.Clamp(pSpeed * 1.4f, 25f, 50f);

        // Vozilo drži razmak prema igraču (brže ako je igrač preblizu, sporije ako je daleko).
        float vs = pSpeed - (gap - targetGap) * 0.3f;
        vs = Mathf.Clamp(vs, pSpeed - 8f, pSpeed + 4f);
        vs = Mathf.Clamp(vs, 12f, 38f);
        actor.ScriptSpeed(vs, 3f);

        bool laneOk;
        if (cutIn)
        {
            // Vozilo mora biti u susjednoj traci; ako je igrač prešao u njegovu traku,
            // vozilo prijeđe u drugu (ako ima mjesta).
            if (actor.Lane == pLane && !actor.ChangingLane)
            {
                laneMismatch += Time.deltaTime;
                if (laneMismatch > 3f && gap > 40f &&
                    Traffic.LaneFree(OtherLane(pLane), actor.Distance, actor.Length, 15f, actor))
                {
                    actor.ChangeLane(OtherLane(pLane), 3f);
                    laneMismatch = 0f;
                }
            }
            else laneMismatch = 0f;
            // Mjesto u traci igrača gdje vozilo ulazi mora biti slobodno.
            laneOk = actor.Lane != pLane && !actor.ChangingLane &&
                     Traffic.LaneFree(pLane, actor.Distance + 8f, actor.Length + 16f, 4f, actor);
            Traffic.Reserve(pLane, pDist, actor.Distance + 40f);
        }
        else
        {
            // Naglo kočenje: vozilo mora biti ispred igrača u njegovoj traci.
            if (actor.Lane != pLane && !actor.ChangingLane)
            {
                laneMismatch += Time.deltaTime;
                if (laneMismatch > 4f && gap > 50f &&
                    Traffic.LaneFree(pLane, actor.Distance, actor.Length, 15f, actor))
                {
                    actor.ChangeLane(pLane, 3f);
                    laneMismatch = 0f;
                }
            }
            else laneMismatch = 0f;
            laneOk = actor.Lane == pLane && !actor.ChangingLane;
            Traffic.Reserve(actor.Lane, pDist, actor.Distance);
        }

        bool ready = laneOk && PlayerReady && Mathf.Abs(gap - targetGap) < (cutIn ? 5f : 8f);
        readyTime = ready ? readyTime + Time.deltaTime : 0f;
        if (readyTime < (cutIn ? 1.5f : 2f)) return;

        // Pojava događaja.
        if (cutIn)
        {
            int fromLane = actor.Lane;
            actor.ChangeLane(pLane, cutInSeconds);
            actor.ScriptSpeed(Mathf.Max(8f, pSpeed - cutInSlowerKmh / 3.6f), 2f);
            Onset($"traka_iz={fromLane}; traka_u={pLane}; razmak_m={F(gap)}; brzina_vozila_kmh={F(actor.SpeedKmh)}; " +
                  $"trajanje_ulaska_s={F(cutInSeconds)}");
        }
        else
        {
            actor.ScriptSpeed(brakeToKmh / 3.6f, brakeDecel);
            Onset($"traka={pLane}; razmak_m={F(gap)}; brzina_vozila_kmh={F(actor.SpeedKmh)}; " +
                  $"usporavanje_ms2={F(brakeDecel)}; do_kmh={F(brakeToKmh)}");
        }
    }

    void SetupObstacle()
    {
        if (Traffic == null) { PlaceObstacleIfReady(); return; }

        // Igrač promijenio traku prije pojave - prepreka ide u njegovu novu traku.
        if (pLane != obstacleLane)
        {
            obstacleLane = pLane;
            readyTime = 0f;
        }
        Traffic.Reserve(obstacleLane, pDist, pDist + 450f);
        // Svake sekunde ponovno pokušaj isprazniti traku ispred igrača.
        if (Mathf.Repeat(Time.time - setupStart, 1f) < Time.deltaTime)
            Traffic.ClearLane(obstacleLane, pDist + 5f, pDist + 450f, pDist);

        PlaceObstacleIfReady();
    }

    void PlaceObstacleIfReady()
    {
        float ahead = Mathf.Max(obstacleMinDistance, pSpeed * obstacleTtc);
        float place = pDist + ahead;
        bool free = Traffic == null || Traffic.LaneFree(obstacleLane, (pDist + place) * 0.5f, ahead + 30f, 0f);
        bool ready = free && PlayerReady && place < highway.PathLength - 40f && Time.time - setupStart > 2f;
        readyTime = ready ? readyTime + Time.deltaTime : 0f;
        if (readyTime < 0.5f) return;

        if (!highway.TryGetLanePointByDistance(place, obstacleLane, out Vector3 pos, out float heading))
        {
            Skip("nema_ceste");
            return;
        }
        var o = CriticalObstacle.Create(pos, heading, place, obstacleLane, eventNo + (int)place);
        obstacles.Add(o);
        obstacleDist = place;
        // Vozila iza igrača u istoj traci neka se maknu u drugu (inače stanu iza prepreke).
        if (Traffic != null) Traffic.ClearLane(obstacleLane, pDist - 400f, pDist - 5f, pDist);
        Onset($"traka={obstacleLane}; razmak_m={F(ahead - PlayerHalfLength)}; ttc_s={F(pSpeed > 0.1f ? ahead / pSpeed : 0f)}");
    }

    // ------------------------------------------------------------------
    // Tunel zatvoren
    // ------------------------------------------------------------------
    float tunnelLine;
    int tunnelPhase;            // 0 žuto, 1 crveno, 2 zeleno
    float tunnelPhaseStart, stopTime, greenTime, rtGreen;
    bool stoppedBeforeLine, ranRed, passedYellow;
    float stopGap;
    string extraEnd = "";

    void SetupTunnel()
    {
        // Najbliži ulaz u tunel ispred (ne preblizu - igrač mora imati vremena).
        if (!highway.TryGetNextTunnelStopLine(pDist + 60f, pDist + 1500f, out float line)) return;
        float trigger = Mathf.Max(tunnelMinDistance, pSpeed * tunnelTtc);
        float toLine = line - pDist - PlayerHalfLength;
        if (toLine > trigger || !PlayerReady) return;

        tunnelLine = line;
        tunnelPhase = 0;
        tunnelPhaseStart = Time.time;
        stoppedBeforeLine = ranRed = passedYellow = false;
        stopTime = greenTime = -1f;
        rtGreen = -1f;
        stopGap = 0f;
        TunnelSignal.Close(line, TrafficLightState.Yellow, "NESREĆA U TUNELU\nSTANITE");
        TrafficVehicle.StopLine = line;
        TrafficVehicle.StopLineVersion++;
        if (Traffic != null) { Traffic.blockForwardFrom = line; Traffic.blockForwardTo = line + 800f; }
        Onset($"razmak_do_crte_m={F(toLine)}; ttc_s={F(pSpeed > 0.1f ? toLine / pSpeed : 0f)}; zuto_s={F(yellowSeconds)}");
    }

    void UpdateTunnel(float t)
    {
        float gap = tunnelLine - pDist - PlayerHalfLength;          // nos auta do crte
        if (gap > -3f) Track(gap, pSpeed);

        if (tunnelPhase == 0 && Time.time - tunnelPhaseStart >= yellowSeconds)
        {
            tunnelPhase = 1;
            tunnelPhaseStart = Time.time;
            TunnelSignal.Close(tunnelLine, TrafficLightState.Red, "NESREĆA U TUNELU\nTUNEL ZATVOREN");
            Log("semafor_crveno", $"br={eventNo}; razmak_do_crte_m={F(gap)}");
        }

        // Prolaz crte (nos auta preko crte) dok nije zeleno.
        if (gap < -0.5f && tunnelPhase < 2 && !ranRed && !passedYellow)
        {
            if (tunnelPhase == 1)
            {
                ranRed = true;
                Log("prolaz_na_crveno", $"br={eventNo}; brzina_kmh={F(car.SpeedKmh)}");
            }
            else passedYellow = true;
        }

        // Igrač je stao prije crte.
        if (!stoppedBeforeLine && !ranRed && !passedYellow && car.SpeedKmh < 1f && gap > -0.5f)
        {
            stoppedBeforeLine = true;
            stopTime = Time.time;
            stopGap = gap;
            Log("zaustavljen", $"br={eventNo}; razmak_do_crte_m={F(gap)}; vrijeme_do_stajanja_s={F(t)}");
        }

        // Zeleno: closureSeconds nakon stajanja (ili kraće ako igrač nije stao).
        float closeFrom = stoppedBeforeLine ? stopTime : tunnelPhaseStart;
        float hold = stoppedBeforeLine ? closureSeconds : 10f;
        if (tunnelPhase == 1 && (ranRed || passedYellow || stoppedBeforeLine || t > 30f) && Time.time - closeFrom >= hold)
        {
            tunnelPhase = 2;
            greenTime = Time.time;
            OpenTunnel();
            Log("semafor_zeleno", $"br={eventNo}; cekanje_s={F(stoppedBeforeLine ? Time.time - stopTime : 0f)}");
        }

        // Polazak na zeleno: gas ili pomak.
        if (tunnelPhase == 2 && rtGreen < 0f && (DriverInput.Throttle > 0.2f || car.SpeedKmh > 3f))
            rtGreen = (Time.time - greenTime) * 1000f;

        bool done = tunnelPhase == 2 && (rtGreen >= 0f || Time.time - greenTime > 20f || !stoppedBeforeLine);
        if (done || t > 150f)
        {
            extraEnd = $"; zaustavio_se={(stoppedBeforeLine ? "da" : "ne")}; razmak_stajanja_m={(stoppedBeforeLine ? F(stopGap) : "")}; " +
                       $"prolaz_na_crveno={(ranRed ? "da" : "ne")}; prolaz_na_zuto={(passedYellow ? "da" : "ne")}; " +
                       $"rt_zeleno_ms={Ms(rtGreen)}";
            EndEvent(done ? "zeleno" : "isteklo");
        }
    }

    void OpenTunnel()
    {
        TunnelSignal.OpenAll();
        TrafficVehicle.StopLine = -1f;
        TrafficVehicle.StopLineVersion++;
        if (Traffic != null) { Traffic.blockForwardFrom = -1f; Traffic.blockForwardTo = -1f; }
    }

    // ------------------------------------------------------------------
    // Pojava, praćenje reakcija, kraj
    // ------------------------------------------------------------------
    void Onset(string details)
    {
        phase = Phase.Active;
        Triggered++;
        onsetTime = Time.time;
        onsetThrottle = DriverInput.Throttle;
        onsetSteer = DriverInput.Steer;
        onsetSpeedKmh = car.SpeedKmh;
        rtBrake = rtGas = rtSteer = rtHorn = -1f;
        minGap = float.MaxValue;
        minTtc = float.MaxValue;
        minSpeedKmh = onsetSpeedKmh;
        crashesAtOnset = car.CrashCount;
        holdUntil = -1f;
        released = false;

        float delay = waitStart >= 0f ? Time.time - waitStart : 0f;
        waitStart = -1f;
        Log("kd_pocetak", $"br={eventNo}; vrsta={Label(type)}; {details}; gas={F(onsetThrottle)}; " +
                          $"plan_km={F(schedule[eventNo - 1].meters / 1000f)}; odgoda_s={F(delay)}");
        Debug.Log($"[Događaji] #{eventNo} {Label(type)} - {details}");
    }

    void UpdateActive()
    {
        float t = Time.time - onsetTime;

        // Reakcije vozača (prva svake vrste).
        bool braking = DriverInput.Brake > brakeThreshold || DriverInput.FullBrake || DriverInput.Handbrake;
        if (rtBrake < 0f && braking) rtBrake = Reaction("kocenje", t);
        if (rtGas < 0f && onsetThrottle > 0.2f && DriverInput.Throttle < onsetThrottle - throttleReleaseDelta)
            rtGas = Reaction("gas_pusten", t);
        if (rtSteer < 0f && Mathf.Abs(DriverInput.Steer - onsetSteer) > steerDelta)
            rtSteer = Reaction("skretanje", t);
        // Truba se bilježi kao reakcija, ali ne ulazi u "prvu reakciju" (ne mijenja vožnju).
        if (rtHorn < 0f && DriverInput.Horn) rtHorn = Reaction("truba", t);

        minSpeedKmh = Mathf.Min(minSpeedKmh, car.SpeedKmh);
        if (type == CriticalEventType.TunnelClosure) { UpdateTunnel(t); return; }

        // Razmak i TTC prema opasnosti (samo dok je igrač u istoj traci).
        bool passed = false;
        if (type == CriticalEventType.Obstacle)
        {
            float gap = obstacleDist - 1.5f - pDist - PlayerHalfLength;
            if (pLane == obstacleLane && gap > -3f) Track(gap, pSpeed);
            passed = pDist > obstacleDist + 20f;      // sudar odmah iza prepreke još pripada događaju
        }
        else if (actor)
        {
            float gap = Gap(actor);
            if (pLane == actor.Lane && gap > -3f) Track(gap, pSpeed - actor.Speed);
            passed = gap < -actor.Length - 20f;

            if (type == CriticalEventType.SuddenBrake)
            {
                // Vozilo koči do brakeToKmh, drži brakeHoldSeconds, pa ubrzava natrag.
                if (holdUntil < 0f && actor.Speed <= brakeToKmh / 3.6f + 0.5f) holdUntil = Time.time + brakeHoldSeconds;
                if (!released && holdUntil > 0f && Time.time > holdUntil)
                {
                    actor.ScriptSpeed(actor.desiredSpeed, 2.5f);
                    released = true;
                }
            }
            else if (!released && t > cutInSeconds + 4f)
            {
                actor.ScriptSpeed(actor.desiredSpeed, 2f);
                released = true;
            }
        }

        if (t >= reactionWindow || (passed && t > 3f)) EndEvent(passed ? "prosao" : "isteklo");
    }

    void Track(float gap, float closing)
    {
        minGap = Mathf.Min(minGap, gap);
        if (closing > 0.1f && gap > 0f) minTtc = Mathf.Min(minTtc, gap / closing);
    }

    float Reaction(string kind, float t)
    {
        float ms = t * 1000f;
        Log("kd_reakcija", $"br={eventNo}; vrsta={Label(type)}; reakcija={kind}; rt_ms={ms:0}");
        return ms;
    }

    void EndEvent(string reason)
    {
        float first = -1f;
        string firstKind = "nema";
        void Consider(float v, string k) { if (v >= 0f && (first < 0f || v < first)) { first = v; firstKind = k; } }
        Consider(rtBrake, "kocenje");
        Consider(rtGas, "gas_pusten");
        Consider(rtSteer, "skretanje");

        bool crash = car.CrashCount > crashesAtOnset;
        if (crash) EventCrashes++;
        if (first >= 0f) { Reacted++; reactionSumMs += first; }

        Log("kd_kraj",
            $"br={eventNo}; vrsta={Label(type)}; prva_reakcija={firstKind}; rt_ms={Ms(first)}; " +
            $"rt_kocenje_ms={Ms(rtBrake)}; rt_gas_ms={Ms(rtGas)}; rt_skretanje_ms={Ms(rtSteer)}; rt_truba_ms={Ms(rtHorn)}; " +
            $"min_razmak_m={(minGap < float.MaxValue ? F(minGap) : "")}; " +
            $"min_ttc_s={(minTtc < float.MaxValue ? F(minTtc) : "")}; " +
            $"brzina_na_pocetku_kmh={F(onsetSpeedKmh)}; najmanja_brzina_kmh={F(minSpeedKmh)}; " +
            $"sudar={(crash ? "da" : "ne")}; zavrsetak={reason}{extraEnd}");
        extraEnd = "";
        Debug.Log($"[Događaji] #{eventNo} kraj: prva reakcija {firstKind} {Ms(first)} ms, sudar {(crash ? "da" : "ne")}");

        ReleaseActor();
        lastEventEnd = Time.time;
        phase = Phase.Waiting;
    }

    void Skip(string reason)
    {
        Skipped++;
        Log("kd_preskocen", $"br={eventNo}; vrsta={Label(type)}; razlog={reason}");
        Debug.Log($"[Događaji] #{eventNo} {Label(type)} preskočen: {reason}");
        ReleaseActor();
        waitStart = -1f;
        phase = Phase.Waiting;
    }

    void ReleaseActor()
    {
        if (type == CriticalEventType.TunnelClosure) OpenTunnel();
        if (actor)
        {
            actor.ClearScript();
            actor.EventControlled = false;
        }
        actor = null;
        if (Traffic != null) Traffic.ClearReservation();
    }

    // Prepreke iza igrača (ili one koje je promet ostavio) uklanjaju se kad su daleko.
    void CleanupObstacles()
    {
        for (int i = obstacles.Count - 1; i >= 0; i--)
        {
            var o = obstacles[i];
            if (o == null) { obstacles.RemoveAt(i); continue; }
            if (pDist - o.RouteDistance > 250f || o.RouteDistance - pDist > 600f)
            {
                Destroy(o.gameObject);
                obstacles.RemoveAt(i);
            }
        }
    }

    void OnDestroy()
    {
        OpenTunnel();
        foreach (var o in obstacles) if (o != null) Destroy(o.gameObject);
        obstacles.Clear();
    }

    void Log(string name, string details) =>
        SessionLog.Event(name, car.SpeedKmh, scenario.CurrentLimit, scenario.DistanceMeters, details);

    static string F(float v) => v.ToString("0.0", CultureInfo.InvariantCulture);
    static string Ms(float v) => v >= 0f ? v.ToString("0", CultureInfo.InvariantCulture) : "";
}
