using UnityEngine;
using UnityEngine.InputSystem;

// Vozač auta: čita tipke (W/S/A/D) i tjera 4 WheelCollidera.
// Pogon na stražnjim, skretanje na prednjim kotačima. Fizika ide u FixedUpdate.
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

    [Header("Vožnja")]
    [Tooltip("Maksimalni okretni moment motora (Nm) po pogonskom kotaču.")]
    public float motorTorque = 2500f;
    [Tooltip("Maksimalna sila kočnice (Nm) po kotaču.")]
    public float brakeTorque = 2500f;
    [Tooltip("Maksimalni kut skretanja prednjih kotača (stupnjevi).")]
    public float maxSteerAngle = 45f;
    [Tooltip("Brzina glađenja skretanja (stupnjevi/s). Veće = brži odziv volana.")]
    public float steerSpeed = 130f;
    [Tooltip("Maksimalna brzina naprijed (m/s) - limiter, sprječava tunneling kroz zidove.")]
    public float maxSpeed = 55f;
    [Tooltip("Pri ovoj brzini (m/s) skretanje je svedeno na highSpeedSteerFactor - protiv prevrtanja u zavoju.")]
    public float steerReductionSpeed = 28f;
    [Tooltip("Udio punog kuta skretanja pri velikoj brzini (0-1). Manje = stabilnije.")]
    [Range(0.1f, 1f)]
    public float highSpeedSteerFactor = 0.35f;

    [Header("Stabilnost")]
    [Tooltip("Koliko se spušta težište ispod roota (m) - protiv prevrtanja.")]
    public float centerOfMassDrop = 0.8f;
    [Tooltip("Jakost anti-roll bara (N) - gura kotač s manjom kompresijom dolje, drži auto ravno u zavoju. 0 = isključeno.")]
    public float antiRollForce = 9000f;

    [Header("Spawn")]
    [Tooltip("Ako je postavljen, auto se na Start spawna na njegov SpawnPoint (garantirana cesta).")]
    public WFCTileGenerator wfcGenerator;
    [Tooltip("Ako je postavljen (autocesta), ima prednost nad wfcGenerator - auto kreće na autocesti.")]
    public HighwayGenerator highwayGenerator;
    [Tooltip("Visina iznad ceste na koju se auto spusti pri spawnu (m) - kotači padnu dolje.")]
    public float spawnRideHeight = 1.0f;

    Rigidbody rb;
    float currentSteerAngle;

    // Za kokpit (brzinomjer + rotacija volana).
    public float SpeedKmh => rb != null ? rb.linearVelocity.magnitude * 3.6f : 0f;
    public float SteerAngle => currentSteerAngle;

    void Start()
    {
        rb = GetComponent<Rigidbody>();
        rb.centerOfMass += Vector3.down * centerOfMassDrop;

        if (highwayGenerator != null)
        {
            Vector3 p = highwayGenerator.SpawnPoint;
            transform.position = new Vector3(p.x, p.y + spawnRideHeight, p.z);
            transform.rotation = Quaternion.Euler(0f, highwayGenerator.SpawnHeading * Mathf.Rad2Deg, 0f);
        }
        else if (wfcGenerator != null)
        {
            Vector3 p = wfcGenerator.SpawnPoint;
            transform.position = new Vector3(p.x, p.y + spawnRideHeight, p.z);
            transform.rotation = Quaternion.identity; // gleda niz cestu (+Z)
        }
    }

    void FixedUpdate()
    {
        if (!acceptInput) return;

        var kb = Keyboard.current;
        if (kb == null) return;

        bool gas = kb.wKey.isPressed;         // W = naprijed
        bool reverse = kb.sKey.isPressed;     // S = rikverc
        bool brakeKey = kb.spaceKey.isPressed; // Space = kočnica
        float steer = (kb.dKey.isPressed ? 1f : 0f) - (kb.aKey.isPressed ? 1f : 0f);

        // Pogon/kočenje. Space koči (prioritet), inače W naprijed / S rikverc.
        float motor = 0f, brake = 0f;
        if (brakeKey)
            brake = brakeTorque;                           // Space -> puna kočnica
        else if (gas)
            motor = motorTorque;
        else if (reverse)
            motor = -motorTorque;
        else
            brake = brakeTorque * 0.1f;                    // otpuštene tipke -> blago usporavanje

        rearLeft.motorTorque = motor;
        rearRight.motorTorque = motor;

        foreach (var w in new[] { frontLeft, frontRight, rearLeft, rearRight })
            w.brakeTorque = brake;

        // Limiter brzine: iznad maxSpeed gasimo motor (i lagano kočimo) da auto ne
        // prijeđe CCD granicu i ne prođe kroz zidove (tunneling).
        if (rb.linearVelocity.sqrMagnitude > 1f)
        {
            float forwardSpeed = Vector3.Dot(rb.linearVelocity, transform.forward);
            if (forwardSpeed > maxSpeed)
            {
                rearLeft.motorTorque = 0f;
                rearRight.motorTorque = 0f;
                if (brake == 0f)
                {
                    rearLeft.brakeTorque = brakeTorque * 0.4f;
                    rearRight.brakeTorque = brakeTorque * 0.4f;
                }
            }
        }

        // Skretanje ovisno o brzini: pun kut pri sporoj vožnji, smanjen pri brzoj
        // (manja bočna sila -> ne prevrće se u zavoju)
        float speed = rb.linearVelocity.magnitude;
        float t = Mathf.Clamp01(speed / steerReductionSpeed);
        float steerLimit = Mathf.Lerp(maxSteerAngle, maxSteerAngle * highSpeedSteerFactor, t);
        float targetAngle = steer * steerLimit;
        currentSteerAngle = Mathf.MoveTowards(currentSteerAngle, targetAngle, steerSpeed * Time.fixedDeltaTime);
        frontLeft.steerAngle = currentSteerAngle;
        frontRight.steerAngle = currentSteerAngle;

        // Anti-roll barovi (prednji + stražnji) - drže auto ravno u zavoju.
        ApplyAntiRoll(frontLeft, frontRight);
        ApplyAntiRoll(rearLeft, rearRight);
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
