using UnityEngine;
using UnityEngine.InputSystem;

// Vozač auta: čita tipkovnicu i kontroler preko DriverInput (gas/kočnica analogni) i tjera 4 WheelCollidera.
// Pogon na stražnjim, skretanje na prednjim kotačima. Fizika ide u FixedUpdate.
//
// Pedale:
//   W        - gas
//   S        - kočnica dok se auto kreće naprijed, rikverc kad se zaustavi
//   Space    - puna kočnica
//   Shift    - ručna kočnica (samo stražnji kotači)
//   R        - reset vozila na spawn
[RequireComponent(typeof(Rigidbody))]
public class CarController : MonoBehaviour
{
    [Tooltip("Ako je isključeno, auto ignorira tipke (za meni/hero pozadinu). Spawn i dalje radi.")]
    public bool acceptInput = true;

    [Header("Kotači")]
    public WheelCollider frontLeft;
    public WheelCollider frontRight;
    public WheelCollider rearLeft;
    public WheelCollider rearRight;

    [Header("Pogon (motor, mjenjač)")]
    public Drivetrain drivetrain = new Drivetrain();
    [Tooltip("Otpor kotrljanja (udio težine). Guma na asfaltu ~0.012-0.015.")]
    public float rollingResistance = 0.013f;

    [Header("Vožnja")]
    [Tooltip("Stari model: okretni moment (Nm) po pogonskom kotaču - koristi se samo ako je useDrivetrain isključen.")]
    public float motorTorque = 1000f;
    [Tooltip("Realni pogon (Drivetrain): moment ovisi o okretajima i stupnju. Isključeno = stari stalni moment.")]
    public bool useDrivetrain = true;
    [Tooltip("Maksimalna sila kočnice (Nm) po kotaču.")]
    public float brakeTorque = 3000f;
    [Tooltip("Maksimalni kut skretanja prednjih kotača (stupnjevi).")]
    public float maxSteerAngle = 38f;
    [Tooltip("Brzina glađenja skretanja (stupnjevi/s). Veće = brži odziv volana.")]
    public float steerSpeed = 140f;
    [Tooltip("Koliko brže se volan vraća u sredinu kad se tipka otpusti.")]
    public float steerReturnSpeedFactor = 1.8f;
    [Tooltip("Maksimalna brzina naprijed (m/s) - motor tu priguši, limiter sprječava tunneling kroz zidove.")]
    public float maxSpeed = 48f;
    [Tooltip("Pri ovoj brzini (m/s) skretanje je svedeno na highSpeedSteerFactor - protiv prevrtanja u zavoju.")]
    public float steerReductionSpeed = 22f;
    [Tooltip("Udio punog kuta skretanja pri velikoj brzini (0-1). Manje = stabilnije.")]
    [Range(0.1f, 1f)]
    public float highSpeedSteerFactor = 0.3f;

    [Header("Otpor i prislanjanje")]
    [Tooltip("Otpor zraka (N po (m/s)^2). Veće = auto sporije ubrzava i prirodnije usporava kad pustiš gas.")]
    public float dragCoefficient = 0.6f;
    [Tooltip("Downforce (N po (m/s)^2) - gura auto na cestu pri velikoj brzini, sprječava proklizavanje u zavoju.")]
    public float downforceCoefficient = 2.0f;
    [Tooltip("Kočenje motorom kad su sve tipke otpuštene, kao udio pune kočnice. 0 = auto samo 'plovi'.")]
    [Range(0f, 0.5f)]
    public float engineBrakeFactor = 0.03f;

    [Header("Rikverc i ručna kočnica")]
    [Tooltip("Udio okretnog momenta dostupan u rikvercu.")]
    [Range(0.1f, 1f)]
    public float reverseTorqueFactor = 0.5f;
    [Tooltip("Maksimalna brzina rikverca (m/s).")]
    public float maxReverseSpeed = 8f;
    [Tooltip("Sila kočnice na stražnjim kotačima kad je povučena ručna (Shift).")]
    public float handbrakeTorque = 4000f;

    [Header("Stabilnost")]
    [Tooltip("Koliko se spušta težište ispod roota (m) - protiv prevrtanja.")]
    public float centerOfMassDrop = 0.55f;
    [Tooltip("Jakost anti-roll bara (N) - gura kotač s manjom kompresijom dolje, drži auto ravno u zavoju. 0 = isključeno.")]
    public float antiRollForce = 7000f;

    [Header("Stabilnost karoserije")]
    [Tooltip("Zamrzni naginjanje i propinjanje - vozilo se ne može prevrnuti (samo skreće). " +
             "Preporučeno za istraživačke sesije: vožnja ostaje stabilna i nakon sudara.")]
    public bool freezeTilt = true;

    [Header("Sudari")]
    [Tooltip("Trenje karoserije pri struganju o zid ili drugo vozilo (0-1). Malo = auto klizi uz ogradu.")]
    [Range(0f, 1f)]
    public float bodyFriction = 0.15f;
    [Tooltip("Najmanja relativna brzina (m/s) koja se broji kao sudar s drugim vozilom.")]
    public float crashSpeedThreshold = 3f;
    [Tooltip("Nakon sudara, ako se auto vrti ili je prevrnut, stabiliziraj ga nakon ovog vremena (s).")]
    public float crashStabilizeDelay = 0.5f;

    [Header("Reset vozila")]
    [Tooltip("Ako je uključeno, prevrnuti auto se sam vrati na cestu nakon autoResetDelay.")]
    public bool autoResetWhenFlipped = true;
    [Tooltip("Koliko sekundi auto smije biti prevrnut prije automatskog reseta.")]
    public float autoResetDelay = 2.5f;
    [Tooltip("Brzina (m/s) ispod koje se auto smatra zaustavljenim pri provjeri prevrtanja.")]
    public float flipSpeedThreshold = 3f;

    [Header("Spawn")]
    [Tooltip("Ako je postavljen, auto se na Start spawna na njegov SpawnPoint (garantirana cesta).")]
    public WFCTileGenerator wfcGenerator;
    [Tooltip("Ako je postavljen (autocesta), ima prednost nad wfcGenerator - auto kreće na autocesti.")]
    public HighwayGenerator highwayGenerator;
    [Tooltip("Visina iznad ceste na koju se auto spusti pri spawnu (m) - kotači padnu dolje.")]
    public float spawnRideHeight = 1.0f;

    Rigidbody rb;
    float currentSteerAngle;
    Vector3 spawnPosition;
    Quaternion spawnRotation;
    float flippedTime;
    float crashStabilizeAt;
    float stuckTime;
    float tiltTime;

    // Za bilježenje podataka (Faza 3) i završni rezultat.
    public int CrashCount { get; private set; }
    public float LastCrashTime { get; private set; } = -1f;
    // Koliko je puta vozilo vraćeno na cestu (tipka R, prevrnut, zaglavio).
    public int ResetCount { get; private set; }

    // Kako je auto zadnji put vraćen na cestu (za dnevnik i automatski test).
    public string LastResetMode { get; private set; } = "";

    // Vraćanje na cestu: najprije traka s 40 m bez prometa, pa s 8 m, do 60 m iza auta.
    static readonly float[] ResetLaneSpacing = { 40f, 8f };
    static readonly string[] ResetModeFree = { "slobodna traka 40 m", "slobodna traka 8 m" };
    const string ResetModeAnyLane = "traka bez obzira na promet";
    const string ResetModeSpawn = "spawn na početku rute";
    const float ResetCarLength = 4.6f, ResetSearchBack = 60f, ResetSearchStep = 15f;

    // Samo za automatski test vraćanja (-testvracanje): koliko prvih koraka traženja
    // slobodne trake preskočiti, kao da su te trake zauzete (0 = normalno; 1 = nema
    // 40 m slobodno; 2 = nigdje nema mjesta, npr. kolona iza sudara).
    public static int TestBlockedResetPasses;

    // Zaključane kontrole (odbrojavanje na početku scenarija, kraj scenarija):
    // tipke se ignoriraju, a auto koči i volan se vraća u sredinu.
    public bool ControlsLocked { get; private set; }
    public void SetControlsLocked(bool locked) => ControlsLocked = locked;

    // Za kokpit (brzinomjer + rotacija volana).
    public float SpeedKmh => rb != null ? rb.linearVelocity.magnitude * 3.6f : 0f;
    public float SteerAngle => currentSteerAngle;
    // Predznak brzine naprijed (m/s) - negativno = vožnja unatrag.
    // Pritisak na gas 0-1 (za okretomjer na ploči).
    public float Throttle { get; private set; }
    public float ForwardSpeed => rb != null ? Vector3.Dot(rb.linearVelocity, transform.forward) : 0f;

    void Start()
    {
        rb = GetComponent<Rigidbody>();
        rb.centerOfMass += Vector3.down * centerOfMassDrop;
        // Kamera vozača je dijete Rigidbodyja - bez interpolacije trza između
        // fizikalnih koraka (FixedUpdate 50 Hz vs. render 60+ Hz).
        rb.interpolation = RigidbodyInterpolation.Interpolate;
        // Više iteracija rješavača = manji prodor u zidove pri jačem guranju.
        rb.solverIterations = Mathf.Max(rb.solverIterations, 12);
        rb.solverVelocityIterations = Mathf.Max(rb.solverVelocityIterations, 4);
        // Zadano Unity izbacuje tijelo iz zida i do 10 m/s - auto se "odbije" od ograde.
        rb.maxDepenetrationVelocity = 3f;
        ApplyBodyPhysics();

        if (freezeTilt)
        {
            // Karoserija se ne može prevrnuti ni propeti - samo zakretati oko Y osi.
            rb.constraints |= RigidbodyConstraints.FreezeRotationX | RigidbodyConstraints.FreezeRotationZ;
        }

        if (highwayGenerator != null)
        {
            Vector3 p = highwayGenerator.SpawnPoint;
            spawnPosition = new Vector3(p.x, p.y + spawnRideHeight, p.z);
            spawnRotation = Quaternion.Euler(0f, highwayGenerator.SpawnHeading * Mathf.Rad2Deg, 0f);
        }
        else if (wfcGenerator != null)
        {
            Vector3 p = wfcGenerator.SpawnPoint;
            spawnPosition = new Vector3(p.x, p.y + spawnRideHeight, p.z);
            spawnRotation = Quaternion.identity; // gleda niz cestu (+Z)
        }
        else
        {
            spawnPosition = transform.position;
            spawnRotation = transform.rotation;
        }

        // Teleport (Transform + Rigidbody): s interpolacijom samo transform.position
        // ne pomakne fizikalno tijelo - auto bi ostao u ishodištu, bez ceste, i propao.
        Teleport(spawnPosition, spawnRotation);

        // Dok se cesta ne izgradi, auto miruje (kinematic) - ne pada u prazninu.
        rb.isKinematic = true;
        StartCoroutine(SnapSpawnToGround());
    }

    // Cesta se gradi proceduralno u prvim frameovima, pa spawn točka zna biti iznad
    // praznine. Pričekaj da podloga postoji i spusti auto na stvarnu visinu ceste.
    System.Collections.IEnumerator SnapSpawnToGround()
    {
        const int maxFrames = 180;
        for (int i = 0; i < maxFrames; i++)
        {
            if (TryGetGroundHeight(spawnPosition, out float groundY))
            {
                // Ne ispuštamo auto s visine: postavljamo ga točno na visinu na kojoj
                // kotači dodiruju cestu (inače kotači u jednom koraku prođu kroz
                // tanki collider ceste, auto propadne i zakrivi se).
                spawnPosition.y = groundY + RestHeight();

                Teleport(spawnPosition, spawnRotation);
                rb.isKinematic = false;
                rb.linearVelocity = Vector3.zero;
                rb.angularVelocity = Vector3.zero;
                Debug.Log($"CarController: spawn na tlu y={groundY:F2} (auto y={spawnPosition.y:F2}).");
                yield break;
            }
            yield return null;
        }
        rb.isKinematic = false;
        Debug.LogWarning("CarController: ispod spawn točke nema tla - auto će pasti. Provjeri generator ceste.");
    }

    // Visina korijena auta na kojoj kotači dodiruju podlogu.
    float RestHeight()
    {
        WheelCollider w = frontLeft != null ? frontLeft : rearLeft;
        if (w == null) return spawnRideHeight;
        // Malo iznad ravnotežnog položaja: auto se spusti 5-10 cm i sjedne na
        // ovjes, umjesto da se odmah nađe stisnut u podlogu.
        return w.radius + w.suspensionDistance + 0.10f;
    }

    // Ako auto izgubi tlo ispod svih kotača dok stoji (zaglavi u collideru ceste),
    // vrati ga na visinu odmora - isti mehanizam kao za spawn.
    void CheckStuck()
    {
        if (rb == null || rb.isKinematic || transform.position.y > 5f) return;

        float speed = rb.linearVelocity.magnitude;
        bool anyGrounded = frontLeft != null && frontLeft.GetGroundHit(out _);

        // (a) zaglavio bez tla ispod kotača
        if (!anyGrounded && speed < 0.5f)
        {
            stuckTime += Time.deltaTime;
            if (stuckTime > 1f)
            {
                RecoverToRoad("auto je zaglavio (nema tla ispod kotača)");
                stuckTime = 0f;
            }
        }
        else stuckTime = 0f;

        // (b) auto je ostao zakrivljen - uspravi ga (istraživačka sesija ne smije
        // ostati u nakrivljenom vozilu). Ne diramo tijekom sudara/okretanja.
        float tilt = Vector3.Angle(transform.up, Vector3.up);
        bool spinning = rb.angularVelocity.magnitude > 1.5f;
        if (tilt > 25f && !spinning)
        {
            tiltTime += Time.deltaTime;
            if (tiltTime > 1.5f)
            {
                RecoverToRoad($"vozilo je bilo nakrivljeno {tilt:F0} stupnjeva");
                tiltTime = 0f;
            }
        }
        else tiltTime = 0f;
    }

    // Vraća auto uspravno na visinu odmora, zadržava smjer vožnje.
    void RecoverToRoad(string reason)
    {
        ResetCount++;
        Vector3 euler = transform.eulerAngles;
        Vector3 pos = transform.position;
        if (TryGetGroundHeight(pos, out float groundY))
            pos.y = groundY + RestHeight();
        Teleport(pos, Quaternion.Euler(0f, euler.y, 0f));

        if (rb != null)
        {
            Vector3 v = rb.linearVelocity;
            v.y = 0f;
            rb.linearVelocity = v;
            rb.angularVelocity = Vector3.zero;
        }
        Debug.Log($"CarController: {reason} - vraćam vozilo na cestu.");
    }

    // Najviši collider ispod zadane točke (osim vlastitih collidera auta).
    bool TryGetGroundHeight(Vector3 worldPos, out float groundY)
    {
        const float up = 5f, down = 40f;
        groundY = 0f;
        bool found = false;
        var hits = Physics.RaycastAll(worldPos + Vector3.up * up, Vector3.down, up + down, ~0, QueryTriggerInteraction.Ignore);
        foreach (var h in hits)
        {
            if (h.collider == null) continue;
            if (h.collider.transform.IsChildOf(transform)) continue; // vlastita karoserija
            if (!found || h.point.y > groundY)
            {
                groundY = h.point.y;
                found = true;
            }
        }
        return found;
    }

    void Update()
    {
        DriverInput.UpdateRumble();

        // Sigurnosna mreža: ako auto ipak propadne ispod svijeta, vrati ga na cestu.
        if (rb != null && !rb.isKinematic && transform.position.y < spawnPosition.y - 30f)
        {
            Debug.LogWarning("CarController: auto je propao ispod ceste - vraćanje na cestu.");
            ResetVehicle();
        }

        if (!acceptInput) return;

        if (!ControlsLocked && DriverInput.ResetPressed)
        {
            ResetVehicle();
            return;
        }

        CheckFlipped();
        CheckCrashStabilization();
        CheckStuck();
    }

    // Sudar s vozilom u prometu - bilježi se i pokreće stabilizaciju ako se auto
    // počne nekontrolirano vrtjeti (udarci znaju zavrtjeti vozilo).
    // Dijagnostika: ako auto uđe u prepreku dublje od 2 cm, ispiši koliko i u što
    // (najviše jednom u sekundi). Promet se ne broji - to su sudari s vozilima.
    float worstPenetration;
    string worstPenetrationWith;
    float nextPenetrationLog;

    void OnCollisionStay(Collision collision)
    {
        if (collision.collider.GetComponentInParent<TrafficVehicle>() != null) return;
        for (int i = 0; i < collision.contactCount; i++)
        {
            var contact = collision.GetContact(i);
            if (contact.separation < worstPenetration)
            {
                worstPenetration = contact.separation;
                worstPenetrationWith = $"{collision.collider.name} (dio auta: {contact.thisCollider.name})";
            }
        }
        if (worstPenetration < -0.02f && Time.time >= nextPenetrationLog)
        {
            Debug.LogWarning($"[Sudar] auto je {-worstPenetration * 100f:F0} cm u '{worstPenetrationWith}' " +
                             $"pri {SpeedKmh:F0} km/h");
            nextPenetrationLog = Time.time + 1f;
            worstPenetration = 0f;
        }
    }

    void OnCollisionEnter(Collision collision)
    {
        float impact = collision.relativeVelocity.magnitude;

        // Vibracija kontrolera na svaki jači udarac (i u barijeru) - jača što je udarac jači.
        if (impact > 3f)
        {
            float hit = Mathf.Clamp01(impact / 25f);
            DriverInput.Rumble(0.35f + 0.65f * hit, 0.15f + 0.55f * hit, 0.2f + 0.3f * hit);
        }

        bool vehicleOrObstacle = collision.collider.GetComponentInParent<TrafficVehicle>() != null ||
                                 collision.collider.GetComponentInParent<CriticalObstacle>() != null;
        if (!vehicleOrObstacle)
        {
            CheckBarrierHit(collision);
            return;
        }
        if (impact < crashSpeedThreshold) return;
        // Sudar = udarac u drugo vozilo ili prepreku iz kritičnog događaja (ograda se broji posebno).

        CrashCount++;
        LastCrashTime = Time.time;
        LastCrashImpactKmh = impact * 3.6f;
        LastCrashWith = collision.collider.GetComponentInParent<CriticalObstacle>() != null ? "prepreka" : "vozilo";
        crashStabilizeAt = Time.time + crashStabilizeDelay;
    }

    // Udarac u ogradu / zid tunela: bočni dodir (normala vodoravna), brzina prema zidu
    // barem barrierHitThreshold. Struganje uz zid daje niz dodira - broji se jednom u sekundi.
    [Tooltip("Najmanja brzina prema ogradi (m/s) da se udarac zabilježi.")]
    public float barrierHitThreshold = 1.5f;
    public int BarrierHits { get; private set; }
    public float LastCrashImpactKmh { get; private set; }
    public string LastCrashWith { get; private set; } = "";
    public float LastBarrierImpactKmh { get; private set; }
    float lastBarrierHit = -10f;

    void CheckBarrierHit(Collision collision)
    {
        if (collision.contactCount == 0 || Time.time - lastBarrierHit < 1f) return;
        Vector3 n = collision.GetContact(0).normal;
        if (Mathf.Abs(n.y) > 0.5f) return;                       // cesta / tlo, ne zid
        float into = Mathf.Abs(Vector3.Dot(collision.relativeVelocity, n));
        if (into < barrierHitThreshold) return;
        lastBarrierHit = Time.time;
        LastBarrierImpactKmh = into * 3.6f;
        BarrierHits++;
    }

    void OnDisable()
    {
        DriverInput.StopRumble();
        FloatingOrigin.Shifted -= OnOriginShifted;
    }

    // Pomak ishodišta svijeta (FloatingOrigin) - zapamćeni spawn se pomiče sa scenom.
    void OnEnable() => FloatingOrigin.Shifted += OnOriginShifted;
    void OnOriginShifted(Vector3 delta) => spawnPosition += delta;

    // Ako se nakon sudara auto vrti ili je nagnut, vrati ga u uspravan položaj
    // (zadrži smjer) i zaustavi rotaciju - vožnja se nastavlja bez 'vrtenja u mjestu'.
    void CheckCrashStabilization()
    {
        if (crashStabilizeAt <= 0f || Time.time < crashStabilizeAt) return;
        crashStabilizeAt = 0f;

        bool spinning = rb.angularVelocity.magnitude > 1.5f;
        bool tilted = Vector3.Dot(transform.up, Vector3.up) < 0.85f;
        if (!spinning && !tilted) return;

        Vector3 euler = transform.eulerAngles;
        Teleport(transform.position, Quaternion.Euler(0f, euler.y, 0f));

        Vector3 v = rb.linearVelocity;
        v.y = 0f;
        rb.linearVelocity = v;
        rb.angularVelocity = Vector3.zero;

        Debug.Log("CarController: vozilo stabilizirano nakon sudara.");
    }

    void FixedUpdate()
    {
        if (!acceptInput || rb == null) return;

        if (ControlsLocked)
        {
            HoldStill();
            return;
        }

        // Tipkovnica + kontroler (vidi DriverInput). Gas i kočnica su analogni 0..1.
        float throttleIn = DriverInput.Throttle;    // W / RT
        float brakeIn = DriverInput.Brake;          // S / LT = kočnica / rikverc
        bool gasKey = throttleIn > 0.01f;
        bool brakeKey = brakeIn > 0.01f;
        bool fullBrakeKey = DriverInput.FullBrake;  // Space / X
        bool handbrakeKey = DriverInput.Handbrake;  // Shift / B
        float steer = DriverInput.Steer;            // A-D / lijevi stick

        float forwardSpeed = Vector3.Dot(rb.linearVelocity, transform.forward);

        // --- Pedale ---
        // S koči dok se auto još kreće naprijed; rikverc uključuje tek kad se skoro zaustavio.
        // Isto vrijedi za W dok se auto još kotrlja unatrag.
        float motor = 0f, brake = 0f;
        bool handbrakeOnly = false;
        float engineBrake = 0f;     // kočenje motorom samo na pogonskim (stražnjim) kotačima

        if (fullBrakeKey)
        {
            brake = brakeTorque;
        }
        else if (handbrakeKey)
        {
            // Ručna kočnica: blokira samo stražnje kotače, prednji i dalje mogu skretati.
            brake = handbrakeTorque;
            handbrakeOnly = true;
        }
        else if (gasKey)
        {
            if (forwardSpeed < -0.5f) brake = brakeTorque;                       // još se kotrlja unatrag
            else motor = useDrivetrain ? 1f : motorTorque * throttleIn * PowerFactor(forwardSpeed) * SpeedHeadroom(forwardSpeed);
        }
        else if (brakeKey)
        {
            if (forwardSpeed > 0.5f) brake = brakeTorque * brakeIn * BrakeFactor(forwardSpeed); // servisna kočnica
            else motor = useDrivetrain ? -1f : -motorTorque * reverseTorqueFactor * brakeIn;   // rikverc
        }
        else if (!useDrivetrain)
        {
            brake = brakeTorque * engineBrakeFactor;                             // kočenje motorom
        }

        Throttle = motor > 0f ? throttleIn : motor < 0f ? brakeIn : 0f;

        if (useDrivetrain)
        {
            // Motor + automatski mjenjač: moment na kotačima ovisi o okretajima i stupnju.
            // Step se zove svaki korak (i bez gasa) da okretaji i stupanj prate brzinu.
            bool reverse = motor < 0f;
            float radius = rearLeft != null ? rearLeft.radius : 0.32f;
            float wheel = drivetrain.Step(forwardSpeed, Throttle, reverse, radius, Time.fixedDeltaTime);
            motor = motor != 0f ? wheel * 0.5f : 0f;                              // dva pogonska kotača
            if (motor > 0f) motor *= SpeedHeadroom(forwardSpeed);
            if (motor == 0f && brake == 0f && forwardSpeed > 1f)
                engineBrake = drivetrain.EngineBrakeTorque() * 0.5f;
        }

        // Rikverc ne prelazi maxReverseSpeed.
        if (motor < 0f && forwardSpeed < -maxReverseSpeed)
            motor = 0f;

        rearLeft.motorTorque = motor;
        rearRight.motorTorque = motor;

        if (handbrakeOnly)
        {
            frontLeft.brakeTorque = 0f;
            frontRight.brakeTorque = 0f;
            rearLeft.brakeTorque = brake;
            rearRight.brakeTorque = brake;
        }
        else
        {
            frontLeft.brakeTorque = brake;
            frontRight.brakeTorque = brake;
            rearLeft.brakeTorque = brake + engineBrake;
            rearRight.brakeTorque = brake + engineBrake;
        }

        float speed = rb.linearVelocity.magnitude;
        // Otpor kotrljanja guma (stalna sila suprotna gibanju).
        if (useDrivetrain && speed > 0.5f && !rb.isKinematic)
            rb.AddForce(-rb.linearVelocity.normalized * (rollingResistance * rb.mass * Physics.gravity.magnitude), ForceMode.Force);

        // Limiter brzine: iznad maxSpeed gasimo motor da auto ne prijeđe CCD granicu
        // i ne prođe kroz zidove (tunneling).
        if (forwardSpeed > maxSpeed)
        {
            rearLeft.motorTorque = 0f;
            rearRight.motorTorque = 0f;
        }

        // Otpor zraka (kvadratni) + prislanjanje na cestu - auto se prirodno zaustavlja
        // kad pustiš gas i ostaje stabilan pri velikoj brzini.
        if (speed > 0.1f)
        {
            rb.AddForce(-rb.linearVelocity * (dragCoefficient * speed), ForceMode.Force);
            rb.AddForce(-transform.up * (downforceCoefficient * speed * speed), ForceMode.Force);
        }

        // Skretanje ovisno o brzini: pun kut pri sporoj vožnji, smanjen pri brzoj
        // (manja bočna sila -> ne prevrće se u zavoju). Pri rikvercu se kut ne smanjuje.
        float speedForSteer = Mathf.Abs(forwardSpeed);
        float t = Mathf.Clamp01(speedForSteer / steerReductionSpeed);
        float steerLimit = Mathf.Lerp(maxSteerAngle, maxSteerAngle * highSpeedSteerFactor, t);
        float targetAngle = steer * steerLimit;

        // Volan se vraća u sredinu brže nego što se okreće - osjećaj kao kod pravog auta.
        bool returning = Mathf.Abs(targetAngle) < Mathf.Abs(currentSteerAngle);
        float rate = steerSpeed * (returning ? steerReturnSpeedFactor : 1f);
        currentSteerAngle = Mathf.MoveTowards(currentSteerAngle, targetAngle, rate * Time.fixedDeltaTime);
        frontLeft.steerAngle = currentSteerAngle;
        frontRight.steerAngle = currentSteerAngle;

        // Anti-roll barovi (prednji + stražnji) - drže auto ravno u zavoju.
        ApplyAntiRoll(frontLeft, frontRight);
        ApplyAntiRoll(rearLeft, rearRight);
    }

    // Okretni moment motora pada s brzinom (kao kod pravog motora), ali ne prebrzo -
    // auto mora bez problema držati 140-160 km/h.
    float PowerFactor(float forwardSpeed)
    {
        float t = Mathf.Clamp01(Mathf.Max(0f, forwardSpeed) / maxSpeed);
        return Mathf.Lerp(0.6f, 1f, 1f - t);
    }

    // Mekani limiter: u zadnjih 3 m/s (≈11 km/h) do maxSpeed gas se postupno gasi,
    // pa auto glatko sjedne na najveću brzinu umjesto da 'siječe' na limiteru.
    float SpeedHeadroom(float forwardSpeed)
    {
        return Mathf.Clamp01((maxSpeed - forwardSpeed) / 3f);
    }

    // Kočnica je slabija pri maloj brzini (nema blokiranja kotača i "zabadanja"),
    // a puna pri velikoj - zaustavljanje traje dulje i djeluje kao pravo vozilo.
    float BrakeFactor(float forwardSpeed)
    {
        return Mathf.Lerp(0.55f, 1f, Mathf.Clamp01(Mathf.Abs(forwardSpeed) / 15f));
    }

    // Vraća auto na cestu (najbliža slobodna traka na istom mjestu rute) i briše svu brzinu.
    // Na spawn samo na samom početku rute: dalje se cesta iza auta briše, pa na spawnu
    // više nema tla - auto bi padao i sigurnosna mreža bi ga vraćala na spawn u petlji.
    public void ResetVehicle()
    {
        if (rb == null) return;
        ResetCount++;

        rb.linearVelocity = Vector3.zero;
        rb.angularVelocity = Vector3.zero;
        if (TryNearestLanePose(out Vector3 lanePos, out Quaternion laneRot, out string mode)) Teleport(lanePos, laneRot);
        else Teleport(spawnPosition, spawnRotation);
        LastResetMode = mode;
        Debug.Log($"CarController: vraćanje na cestu ({mode}).");

        currentSteerAngle = 0f;
        if (frontLeft != null) frontLeft.steerAngle = 0f;
        if (frontRight != null) frontRight.steerAngle = 0f;
        flippedTime = 0f;
    }

    // Točka na sredini trake (vanjska, pa unutarnja) na mjestu auta ili malo iza - za
    // vraćanje na cestu (tipka R, prevrnut auto, propao ispod ceste). Redom:
    //   1) traka bez prometa 40 m ispred i iza;
    //   2) traka s barem 8 m razmaka (gust promet - npr. kolona iza sudara - često nigdje
    //      nema 40 m, a vraćanje i dalje mora ostati na ovom dijelu ceste);
    //   3) traka na mjestu auta bez obzira na promet (vanjska, pa unutarnja).
    // Točka mora imati cestu (tlo) ispod sebe. Vraća false samo na početku rute ili bez
    // generatora - tada spawn, koji tamo ima cestu.
    bool TryNearestLanePose(out Vector3 pos, out Quaternion rot, out string mode)
    {
        pos = spawnPosition;
        rot = spawnRotation;
        mode = ResetModeSpawn;
        var hw = highwayGenerator;
        if (hw == null || !hw.TryGetRoutePosition(transform.position, out float d, out _)) return false;
        if (d < hw.spawnPathIndex * hw.stepLength) return false;      // na početku rute - spawn

        var traffic = TrafficManager.Instance;
        for (int pass = 0; pass < ResetLaneSpacing.Length; pass++)
        {
            if (pass < TestBlockedResetPasses) continue;              // samo automatski test
            for (float back = 0f; back <= ResetSearchBack; back += ResetSearchStep)
            {
                for (int lane = 1; lane >= 0; lane--)
                {
                    float dd = d - back;
                    if (traffic != null && !traffic.LaneFree(lane, dd, ResetCarLength, ResetLaneSpacing[pass])) continue;
                    if (!LanePose(hw, dd, lane, out pos, out rot)) continue;
                    mode = ResetModeFree[pass];
                    return true;
                }
            }
        }

        Debug.LogWarning("CarController: uz auto nema slobodne trake - vraćen u traku na istom mjestu, bez obzira na promet.");
        for (int lane = 1; lane >= 0; lane--)
        {
            if (!LanePose(hw, d, lane, out pos, out rot)) continue;
            mode = ResetModeAnyLane;
            return true;
        }
        return false;
    }

    // Točka u traci s tlom ispod; bez tla (komad ceste nije izgrađen) - false.
    bool LanePose(HighwayGenerator hw, float distance, int lane, out Vector3 pos, out Quaternion rot)
    {
        pos = spawnPosition;
        rot = spawnRotation;
        if (!hw.TryGetLanePointByDistance(distance, lane, out Vector3 p, out float heading)) return false;
        if (!TryGetGroundHeight(p, out float groundY)) return false;
        pos = new Vector3(p.x, groundY + RestHeight(), p.z);
        rot = Quaternion.Euler(0f, heading * Mathf.Rad2Deg, 0f);
        return true;
    }

    // Premješta auto i Transform i Rigidbody - s uključenom interpolacijom samo
    // transform.position bi interpolacija u sljedećem frameu "vratila" natrag.
    void Teleport(Vector3 pos, Quaternion rot)
    {
        transform.SetPositionAndRotation(pos, rot);
        if (rb != null)
        {
            rb.position = pos;
            rb.rotation = rot;
        }
    }

    // Karoserija klizi uz zidove (lim o beton), umjesto da "zapne" trenjem gume (0.6)
    // i zaustavi se ili zavrti. Zove se i iz Cockpita nakon dodavanja collidera retrovizora.
    PhysicsMaterial bodyPhysics;

    public void ApplyBodyPhysics()
    {
        if (bodyPhysics == null)
        {
            bodyPhysics = new PhysicsMaterial("CarBody")
            {
                dynamicFriction = bodyFriction,
                staticFriction = bodyFriction,
                bounciness = 0f,
                frictionCombine = PhysicsMaterialCombine.Minimum,
                bounceCombine = PhysicsMaterialCombine.Minimum,
            };
        }
        foreach (var col in GetComponentsInChildren<Collider>(true))
            if (!(col is WheelCollider)) col.sharedMaterial = bodyPhysics;
    }

    // Zaključane kontrole: bez gasa, puna kočnica, volan u sredinu.
    void HoldStill()
    {
        Throttle = 0f;
        if (useDrivetrain && rb != null)
            drivetrain.Step(Vector3.Dot(rb.linearVelocity, transform.forward), 0f, false,
                            rearLeft != null ? rearLeft.radius : 0.32f, Time.fixedDeltaTime);
        foreach (var w in new[] { frontLeft, frontRight, rearLeft, rearRight })
        {
            if (w == null) continue;
            w.motorTorque = 0f;
            w.brakeTorque = brakeTorque;
        }
        currentSteerAngle = Mathf.MoveTowards(currentSteerAngle, 0f, steerSpeed * Time.fixedDeltaTime);
        if (frontLeft != null) frontLeft.steerAngle = currentSteerAngle;
        if (frontRight != null) frontRight.steerAngle = currentSteerAngle;
    }

    // Prevrnuti auto blokira vožnju - nakon autoResetDelay ga vratimo na cestu.
    void CheckFlipped()
    {
        if (!autoResetWhenFlipped || rb == null) return;

        bool flipped = transform.up.y < 0.2f && rb.linearVelocity.magnitude < flipSpeedThreshold;
        flippedTime = flipped ? flippedTime + Time.deltaTime : 0f;

        if (flippedTime >= autoResetDelay)
            ResetVehicle();
    }

    // Anti-roll bar: razlika kompresije ovjesa lijevo/desno -> suprotna sila na
    // Rigidbody kod svakog kotača. Smanjuje nagib karoserije i sprječava prevrtanje.
    void ApplyAntiRoll(WheelCollider left, WheelCollider right)
    {
        if (antiRollForce <= 0f) return;

        float travelL = WheelTravel(left, out bool groundedL);
        float travelR = WheelTravel(right, out bool groundedR);

        float force = (travelL - travelR) * antiRollForce;

        if (groundedL)
            rb.AddForceAtPosition(left.transform.up * -force, left.transform.position);
        if (groundedR)
            rb.AddForceAtPosition(right.transform.up * force, right.transform.position);
    }

    // Kompresija ovjesa kotača (0 = u zraku/pun hod, 1 = potpuno stisnut).
    float WheelTravel(WheelCollider wheel, out bool grounded)
    {
        grounded = wheel.GetGroundHit(out WheelHit hit);
        if (!grounded) return 1f;
        return (-wheel.transform.InverseTransformPoint(hit.point).y - wheel.radius) / wheel.suspensionDistance;
    }
}
