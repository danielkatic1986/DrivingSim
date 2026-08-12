using UnityEngine;
using UnityEngine.InputSystem;

// Privremena FPS-like kontrola dok ne dodamo pravo vozilo.
// Miš = gledanje (yaw/pitch), strelice = kretanje (naprijed/natrag/strafe).
// Na Start se pozicionira na WFCTileGenerator-ov spawn point (garantirano cesta).
public class ChunkMover : MonoBehaviour
{
    public float speed = 15f;
    public float mouseSensitivity = 0.15f;
    public float eyeHeight = 1.6f;

    [Tooltip("Ako je postavljen, na Start se pozicionira na njegov SpawnPoint (garantirana cesta).")]
    public WFCTileGenerator wfcGenerator;

    float yaw;
    float pitch;

    void Start()
    {
        if (wfcGenerator != null)
        {
            Vector3 p = wfcGenerator.SpawnPoint;
            transform.position = new Vector3(p.x, p.y + eyeHeight, p.z);
            // Gledaj ravno naprijed niz cestu - ne oslanjaj se na rotaciju spremljenu u sceni
            // (ta je zamišljena za edit-time snimanje terena, ne za spawn igrača).
            transform.rotation = Quaternion.identity;
        }

        yaw = transform.eulerAngles.y;
        pitch = transform.eulerAngles.x;

        Cursor.lockState = CursorLockMode.Locked;
        Cursor.visible = false;
    }

    void Update()
    {
        var mouse = Mouse.current;
        if (mouse != null)
        {
            // mouse.delta je već pomak OD PROŠLOG FRAMEA (u pikselima), ne brzina po sekundi -
            // množenje s Time.deltaTime bi ga gušilo ~60x pri 60 FPS, zato ide bez njega.
            Vector2 delta = mouse.delta.ReadValue();
            yaw += delta.x * mouseSensitivity;
            pitch -= delta.y * mouseSensitivity;
            pitch = Mathf.Clamp(pitch, -89f, 89f);
            transform.rotation = Quaternion.Euler(pitch, yaw, 0f);
        }

        var kb = Keyboard.current;
        if (kb == null) return;

        Vector3 move = Vector3.zero;
        if (kb.upArrowKey.isPressed) move += transform.forward;
        if (kb.downArrowKey.isPressed) move -= transform.forward;
        if (kb.rightArrowKey.isPressed) move += transform.right;
        if (kb.leftArrowKey.isPressed) move -= transform.right;

        transform.position += move.normalized * speed * Time.deltaTime;
    }
}
