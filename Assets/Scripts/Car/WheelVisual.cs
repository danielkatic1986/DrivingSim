using UnityEngine;

// Vizualni kotač (mesh) prati fizički WheelCollider - poziciju i rotaciju
// (okretanje + zakret skretanja) računa PhysX, mi samo kopiramo na mesh.
public class WheelVisual : MonoBehaviour
{
    [Tooltip("WheelCollider čiju pozu ovaj mesh prati.")]
    public WheelCollider wheelCollider;

    void Update()
    {
        if (wheelCollider == null) return;
        wheelCollider.GetWorldPose(out Vector3 pos, out Quaternion rot);
        transform.SetPositionAndRotation(pos, rot);
    }
}
