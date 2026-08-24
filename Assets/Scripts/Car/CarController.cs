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

    [Header("Stabilnost")]
    [Tooltip("Koliko se spušta težište ispod roota (m) - protiv prevrtanja.")]
    public float centerOfMassDrop = 0.8f;

    [Header("Spawn")]
    [Tooltip("Ako je postavljen, auto se na Start spawna na njegov SpawnPoint (garantirana cesta).")]
    public WFCTileGenerator wfcGenerator;
    [Tooltip("Visina iznad ceste na koju se auto spusti pri spawnu (m) - kotači padnu dolje.")]
    public float spawnRideHeight = 1.0f;

    Rigidbody rb;
    float currentSteerAngle;

    void Start()
    {
        rb = GetComponent<Rigidbody>();
        rb.centerOfMass += Vector3.down * centerOfMassDrop;

        if (wfcGenerator != null)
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

        // Skretanje: prednji kotači, glatko lerpano prema ciljanom kutu.
        float targetAngle = steer * maxSteerAngle;
        currentSteerAngle = Mathf.MoveTowards(currentSteerAngle, targetAngle, steerSpeed * Time.fixedDeltaTime);
        frontLeft.steerAngle = currentSteerAngle;
        frontRight.steerAngle = currentSteerAngle;
    }
}
