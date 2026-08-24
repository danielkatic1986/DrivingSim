using UnityEngine;

// Vizualni kotač (mesh) prati fizički WheelCollider - poziciju i rotaciju
// (okretanje + zakret skretanja) računa PhysX, mi samo kopiramo na mesh.
public class WheelVisual : MonoBehaviour
{
    [Tooltip("WheelCollider čiju pozu ovaj mesh prati.")]
    public WheelCollider wheelCollider;

    [Tooltip("Korekcija rotacije mesha (Unity cilindar ima os po Y; kotač se vrti oko X, pa treba 90° po Z).")]
    public Vector3 meshRotationOffset = new Vector3(0f, 0f, 90f);

    void Update()
    {
        if (wheelCollider == null) return;
        wheelCollider.GetWorldPose(out Vector3 pos, out Quaternion rot);
        transform.SetPositionAndRotation(pos, rot * Quaternion.Euler(meshRotationOffset));
    }
}
