using UnityEngine;

// Kinematografska kamera glavnog menija: polako kruži oko mete (auta)
// na fiksnoj visini i udaljenosti, uvijek gledajući u nju.
public class MenuCameraOrbit : MonoBehaviour
{
    [Tooltip("Oko čega kamera kruži (auto).")]
    public Transform target;

    [Tooltip("Vodoravna udaljenost od mete (m).")]
    public float radius = 8f;
    [Tooltip("Visina kamere iznad mete (m).")]
    public float height = 3f;
    [Tooltip("Brzina kruženja (stupnjevi/s). Negativno = obrnuti smjer.")]
    public float speed = 10f;

    float angle;

    void Update()
    {
        if (target == null) return;

        angle += speed * Time.deltaTime;
        float rad = angle * Mathf.Deg2Rad;
        Vector3 offset = new Vector3(Mathf.Sin(rad), 0f, Mathf.Cos(rad)) * radius;
        transform.position = target.position + offset + Vector3.up * height;
        transform.LookAt(target.position + Vector3.up * height * 0.3f);
    }
}
