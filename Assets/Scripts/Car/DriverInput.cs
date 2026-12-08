using System.Collections.Generic;
using System.Globalization;
using System.Text;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;
using UnityEngine.InputSystem.LowLevel;

// Ulaz vozača: tipkovnica i kontroler zajedno - koji god se koristi, radi.
// Gas, kočnica i volan na kontroleru su analogni.
//
//   radnja              tipkovnica   kontroler (Xbox / PlayStation)
//   gas                 W            RT / R2
//   kočnica / rikverc   S            LT / L2
//   puna kočnica        Space        X / Kvadrat
//   ručna kočnica       Shift        B / Krug
//   volan               A / D        lijeva palica
//   pogled lijevo/desno Q / E        desna palica
//   vraćanje na cestu   R            Y / Trokut
//   pauza               Esc          Start / Options
//   natrag u izborniku  Backspace    B / Krug        (u vožnji je B ručna kočnica)
//   duga svjetla        G            klik desne palice (R3)
//   način svjetala      H            Select / Share (AUTO / upaljena / ugašena)
//   truba               T            klik lijeve palice (L3)
//
// Kontroleri koje Unity prepozna kao Gamepad (Xbox, PlayStation...) rade odmah.
// Svaki drugi kontroler (Unity ga vidi samo kao Joystick, npr. GameSir na Linuxu) se
// podesi jednom u igri (Postavke > Podesi kontroler ili F1; jedna tipka: Postavke > Promijeni jednu tipku) - postavke se spremaju po modelu kontrolera.
// Podešavanje se može napraviti i za prepoznati Gamepad, tada vrijedi ono.
public static class DriverInput
{
    // Mrtva zona okidača (gas/kočnica) - lagani dodir ne pokreće auto.
    public static float TriggerDeadzone = 0.05f;
    // Krivulja palice za volan: >1 = finije upravljanje oko sredine (stabilnije pri brzini).
    public static float SteerCurve = 1.6f;
    // Dok traje podešavanje kontrolera, igra ne dobiva nikakav ulaz.
    public static bool Suspended;

    public enum Act { SteerRight, SteerLeft, Gas, Brake, FullBrake, Handbrake, LookRight, LookLeft, Reset, Pause, MenuUp, MenuDown, Submit, Back, HighBeam, Horn, Lights, Count }

    // Nazivi radnji za prikaz (Postavke > tester). Redoslijed kao u Act.
    static readonly string[] ActLabel =
    {
        "volan desno", "volan lijevo", "gas", "kočnica", "puna kočnica", "ručna kočnica",
        "pogled desno", "pogled lijevo", "vrati na cestu", "pauza", "izbornik gore", "izbornik dolje",
        "potvrdi", "natrag", "duga svjetla", "truba", "svjetla",
    };

    static Keyboard Kb => Suspended ? null : Keyboard.current;

    // Kontroler koji se zadnji koristio (Gamepad ili generički Joystick).
    public static InputDevice ActiveDevice
    {
        get
        {
            // Prepoznati Gamepad ima prednost: neki kontroleri na Linuxu uz Gamepad stvore
            // i zaseban Joystick (npr. senzori pokreta) koji stalno šalje podatke.
            var g = Gamepad.current;
            if (g == null && Gamepad.all.Count > 0) g = Gamepad.all[0];
            var j = Joystick.current;
            if (j == null && Joystick.all.Count > 0) j = Joystick.all[0];
            if (g == null) return j;
            if (j != null && j.lastUpdateTime > g.lastUpdateTime && GetMapping(j) != null) return j;
            return g;
        }
    }

    // Standardni Gamepad bez vlastitog podešavanja.
    static Gamepad Pad
    {
        get
        {
            if (Suspended) return null;
            var g = ActiveDevice as Gamepad;
            return g != null && GetMapping(g) == null ? g : null;
        }
    }

    // Podešeni kontroler (bilo koji).
    static Mapping Map
    {
        get
        {
            if (Suspended) return null;
            var d = ActiveDevice;
            return d != null ? GetMapping(d) : null;
        }
    }

    public static bool HasGamepad => Pad != null || Map != null;

    // Gas 0-1
    public static float Throttle
    {
        get
        {
            float v = Kb != null && Kb.wKey.isPressed ? 1f : 0f;
            var pad = Pad; if (pad != null) v = Mathf.Max(v, Trigger(pad.rightTrigger.ReadValue()));
            var m = Map; if (m != null) v = Mathf.Max(v, m.V(Act.Gas));
            return v;
        }
    }

    // Kočnica / rikverc 0-1
    public static float Brake
    {
        get
        {
            float v = Kb != null && Kb.sKey.isPressed ? 1f : 0f;
            var pad = Pad; if (pad != null) v = Mathf.Max(v, Trigger(pad.leftTrigger.ReadValue()));
            var m = Map; if (m != null) v = Mathf.Max(v, m.V(Act.Brake));
            return v;
        }
    }

    public static bool FullBrake =>
        (Kb != null && Kb.spaceKey.isPressed) || (Pad != null && Pad.buttonWest.isPressed) ||
        (Map != null && Map.P(Act.FullBrake));

    public static bool Handbrake =>
        (Kb != null && (Kb.leftShiftKey.isPressed || Kb.rightShiftKey.isPressed)) ||
        (Pad != null && Pad.buttonEast.isPressed) || (Map != null && Map.P(Act.Handbrake));

    // Volan -1 (lijevo) .. 1 (desno)
    public static float Steer
    {
        get
        {
            float keys = 0f;
            if (Kb != null) keys = (Kb.dKey.isPressed ? 1f : 0f) - (Kb.aKey.isPressed ? 1f : 0f);
            float x;
            var pad = Pad; var m = Map;
            if (pad != null) x = pad.leftStick.ReadValue().x;   // Input System već ima mrtvu zonu palice
            else if (m != null) x = m.V(Act.SteerRight) - m.V(Act.SteerLeft);
            else return keys;
            float stick = Mathf.Sign(x) * Mathf.Pow(Mathf.Abs(x), SteerCurve);
            return Mathf.Abs(stick) > Mathf.Abs(keys) ? stick : keys;
        }
    }

    // Pogled lijevo/desno -1 .. 1
    public static float Look
    {
        get
        {
            float keys = 0f;
            if (Kb != null) keys = (Kb.eKey.isPressed ? 1f : 0f) - (Kb.qKey.isPressed ? 1f : 0f);
            float x;
            var pad = Pad; var m = Map;
            if (pad != null) x = pad.rightStick.ReadValue().x;
            else if (m != null) x = m.V(Act.LookRight) - m.V(Act.LookLeft);
            else return keys;
            return Mathf.Abs(x) > Mathf.Abs(keys) ? x : keys;
        }
    }

    public static bool ResetPressed =>
        (Kb != null && Kb.rKey.wasPressedThisFrame) || (Pad != null && Pad.buttonNorth.wasPressedThisFrame) ||
        (Map != null && Map.D(Act.Reset));

    public static bool PausePressed =>
        (Kb != null && Kb.escapeKey.wasPressedThisFrame) || (Pad != null && Pad.startButton.wasPressedThisFrame) ||
        (Map != null && Map.D(Act.Pause));

    // Duga svjetla uključi/isključi (Headlights).
    public static bool HighBeamPressed =>
        (Kb != null && Kb.gKey.wasPressedThisFrame) || (Pad != null && Pad.rightStickButton.wasPressedThisFrame) ||
        (Map != null && Map.D(Act.HighBeam));

    // Način svjetala (automatski / upaljena / ugašena): H / Select (Share, View).
    public static bool LightsPressed =>
        (Kb != null && Kb.hKey.wasPressedThisFrame) || (Pad != null && Pad.selectButton.wasPressedThisFrame) ||
        (Map != null && Map.D(Act.Lights));

    // Truba (drži): T / L3 (klik lijeve palice).
    public static bool Horn =>
        (Kb != null && Kb.tKey.isPressed) || (Pad != null && Pad.leftStickButton.isPressed) ||
        (Map != null && Map.P(Act.Horn));

    // Natrag u izborniku (zatvori postavke, nastavi iz pauze).
    public static bool BackPressed =>
        (Kb != null && Kb.backspaceKey.wasPressedThisFrame) || (Pad != null && Pad.buttonEast.wasPressedThisFrame) ||
        (Map != null && Map.D(Act.Back));

    // ------------------------------------------------------------------
    // Izbornici s podešenim (ne-Gamepad) kontrolerom. Pravi Gamepad ide kroz Unity UI sam.
    // ------------------------------------------------------------------
    public static bool ManualMenu
    {
        get
        {
            var d = ActiveDevice;
            return !Suspended && d != null && !(d is Gamepad) && GetMapping(d) != null;
        }
    }

    // Smjer samo u frameu kad je pritisnut (-1/0/1 po osi).
    // Osim podešenih radnji, uvijek radi i d-pad (hat) te glavna palica joysticka,
    // čak i ako d-pad u podešavanju nije dobro uhvaćen.
    public static Vector2 MenuNav
    {
        get
        {
            var m = Map;
            if (m == null) return Vector2.zero;
            var raw = RawNavDown();
            float x = (m.D(Act.SteerRight) ? 1f : 0f) - (m.D(Act.SteerLeft) ? 1f : 0f) + raw.x;
            float y = (m.D(Act.MenuUp) ? 1f : 0f) - (m.D(Act.MenuDown) ? 1f : 0f) + raw.y;
            return new Vector2(Mathf.Clamp(x, -1f, 1f), Mathf.Clamp(y, -1f, 1f));
        }
    }

    // D-pad preko HatRawX1/Y1 (vidi PatchDroppedControls): x desno +, y gore +.
    static Vector2 HatRaw(InputDevice d)
    {
        var x = d.TryGetChildControl<AxisControl>("HatRawX1");
        var y = d.TryGetChildControl<AxisControl>("HatRawY1");
        return new Vector2(x != null ? x.ReadValue() : 0f, y != null ? y.ReadValue() : 0f);
    }

    static int navFrame = -1;
    static Vector2 navPrev, navNow;

    static Vector2 RawNavDown()
    {
        if (navFrame != Time.frameCount)
        {
            navFrame = Time.frameCount;
            navPrev = navNow;
            navNow = Vector2.zero;
            if (!Suspended && ActiveDevice is Joystick j)
            {
                Vector2 v = HatRaw(j);
                if (v.sqrMagnitude < 0.25f && j.hatswitch != null) v = j.hatswitch.ReadValue();
                if (v.sqrMagnitude < 0.25f && j.stick != null) v = j.stick.ReadValue();
                navNow = new Vector2(Mathf.Abs(v.x) > 0.6f ? Mathf.Sign(v.x) : 0f,
                                     Mathf.Abs(v.y) > 0.6f ? Mathf.Sign(v.y) : 0f);
            }
        }
        return new Vector2(navNow.x != navPrev.x ? navNow.x : 0f, navNow.y != navPrev.y ? navNow.y : 0f);
    }

    public static bool MenuSubmit => Map != null && Map.D(Act.Submit);

    static float Trigger(float v) => v < TriggerDeadzone ? 0f : (v - TriggerDeadzone) / (1f - TriggerDeadzone);

    // ------------------------------------------------------------------
    // Podešeni kontroleri: svaka radnja = jedna os ili tipka uređaja, s vrijednošću
    // u mirovanju (rest) i na kraju hoda (peak). Tako rade i okidači koji miruju na -1,
    // osi koje idu naopako, digitalni okidači, d-pad kao tipke ili kao os...
    // ------------------------------------------------------------------
    public class Binding
    {
        public AxisControl control;
        public string path;
        public float rest, peak;

        int frame = -1;
        bool now, prev;

        // 0..1 - koliko je radnja pritisnuta.
        public float Value
        {
            get
            {
                if (control == null) return 0f;
                float range = peak - rest;
                if (Mathf.Abs(range) < 1e-4f) return 0f;
                float t = (control.ReadValue() - rest) / range;
                return Mathf.Clamp01((t - 0.08f) / 0.92f);
            }
        }

        void Tick()
        {
            if (frame == Time.frameCount) return;
            frame = Time.frameCount;
            prev = now;
            now = Value > 0.5f;
        }

        public bool Pressed { get { Tick(); return now; } }
        public bool Down { get { Tick(); return now && !prev; } }
    }

    class Mapping
    {
        public readonly Binding[] b = new Binding[(int)Act.Count];
        public float V(Act a) => b[(int)a] != null ? b[(int)a].Value : 0f;
        public bool P(Act a) => b[(int)a] != null && b[(int)a].Pressed;
        public bool D(Act a) => b[(int)a] != null && b[(int)a].Down;
    }

    static readonly Dictionary<int, Mapping> mappings = new Dictionary<int, Mapping>();

    static string PrefsKey(InputDevice d) => "DriverInput.Map." + d.layout + "|" + d.description.product;

    public static bool HasMapping(InputDevice d) => d != null && GetMapping(d) != null;

    static Mapping GetMapping(InputDevice d)
    {
        if (mappings.TryGetValue(d.deviceId, out var m)) return m;
        m = Load(d);
        mappings[d.deviceId] = m;
        return m;
    }

    static Mapping Load(InputDevice d)
    {
        string data = PlayerPrefs.GetString(PrefsKey(d), "");
        if (string.IsNullOrEmpty(data)) return null;
        var m = new Mapping();
        foreach (var line in data.Split('\n'))
        {
            var p = line.Split(';');
            if (p.Length != 4 || !int.TryParse(p[0], out int a) || a < 0 || a >= (int)Act.Count) continue;
            var c = d.TryGetChildControl<AxisControl>(p[1]);
            if (c == null) continue;
            m.b[a] = new Binding
            {
                control = c, path = p[1],
                rest = float.Parse(p[2], CultureInfo.InvariantCulture),
                peak = float.Parse(p[3], CultureInfo.InvariantCulture),
            };
        }
        return m;
    }

    public static string ActName(Act a) => (int)a < ActLabel.Length ? ActLabel[(int)a] : a.ToString();

    // Trenutne veze za kontroler (kopija): spremljeno podešavanje, a za standardni Gamepad
    // bez podešavanja - standardni raspored. Za promjenu samo jedne radnje (ControllerSetup).
    public static Binding[] CurrentBindings(InputDevice d)
    {
        var res = new Binding[(int)Act.Count];
        if (d == null) return res;
        var m = GetMapping(d);
        if (m != null)
        {
            for (int i = 0; i < res.Length; i++) res[i] = m.b[i];
            return res;
        }
        if (d is Gamepad)
        {
            void Def(Act a, string path, float rest, float peak)
            {
                var c = d.TryGetChildControl<AxisControl>(path);
                if (c != null) res[(int)a] = new Binding { control = c, path = path, rest = rest, peak = peak };
            }
            Def(Act.SteerRight, "leftStick/x", 0f, 1f);
            Def(Act.SteerLeft, "leftStick/x", 0f, -1f);
            Def(Act.Gas, "rightTrigger", 0f, 1f);
            Def(Act.Brake, "leftTrigger", 0f, 1f);
            Def(Act.FullBrake, "buttonWest", 0f, 1f);
            Def(Act.Handbrake, "buttonEast", 0f, 1f);
            Def(Act.LookRight, "rightStick/x", 0f, 1f);
            Def(Act.LookLeft, "rightStick/x", 0f, -1f);
            Def(Act.Reset, "buttonNorth", 0f, 1f);
            Def(Act.Pause, "start", 0f, 1f);
            Def(Act.MenuUp, "dpad/up", 0f, 1f);
            Def(Act.MenuDown, "dpad/down", 0f, 1f);
            Def(Act.Submit, "buttonSouth", 0f, 1f);
            Def(Act.Back, "buttonEast", 0f, 1f);
            Def(Act.HighBeam, "rightStickButton", 0f, 1f);
            Def(Act.Horn, "leftStickButton", 0f, 1f);
            Def(Act.Lights, "select", 0f, 1f);
        }
        return res;
    }

    // ControllerSetup sprema rezultat podešavanja.
    public static void SaveMapping(InputDevice d, Binding[] bindings)
    {
        var sb = new StringBuilder();
        var m = new Mapping();
        for (int i = 0; i < bindings.Length && i < (int)Act.Count; i++)
        {
            var b = bindings[i];
            if (b == null || b.control == null) continue;
            m.b[i] = b;
            sb.Append(i).Append(';').Append(b.path).Append(';')
              .Append(b.rest.ToString(CultureInfo.InvariantCulture)).Append(';')
              .Append(b.peak.ToString(CultureInfo.InvariantCulture)).Append('\n');
        }
        PlayerPrefs.SetString(PrefsKey(d), sb.ToString());
        PlayerPrefs.Save();
        mappings[d.deviceId] = m;
        Debug.Log($"[Input] Spremljeno podešavanje za {d.displayName}:\n{sb}");
    }

    // Na koje je radnje vezana kontrola (za tester u postavkama). Prazno = ni na što.
    public static string ActsUsing(InputDevice d, InputControl c)
    {
        var m = d != null ? GetMapping(d) : null;
        if (m == null)
        {
            if (!(d is Gamepad g)) return "";
            // Standardni raspored prepoznatog Gamepada.
            if (c == g.rightTrigger) return "gas";
            if (c == g.leftTrigger) return "kočnica";
            if (c == g.buttonWest) return "puna kočnica";
            if (c == g.buttonEast) return "ručna kočnica, natrag";
            if (c == g.buttonNorth) return "vrati na cestu";
            if (c == g.buttonSouth) return "potvrdi";
            if (c == g.startButton) return "pauza";
            if (c == g.rightStickButton) return "duga svjetla";
            if (c.parent == g.leftStick) return "volan";
            if (c.parent == g.rightStick) return "pogled";
            if (c.parent == g.dpad) return "izbornik";
            return "";
        }
        var sb = new StringBuilder();
        for (int i = 0; i < m.b.Length; i++)
        {
            var b = m.b[i];
            if (b == null || b.control != c) continue;
            // Ista os za dva smjera (npr. volan lijevo/desno): pokaži samo smjer koji je sad pritisnut.
            float v = c is AxisControl a ? a.ReadValue() : 0f;
            if (Mathf.Abs(v - b.rest) > 0.3f && Mathf.Sign(v - b.rest) != Mathf.Sign(b.peak - b.rest)) continue;
            if (sb.Length > 0) sb.Append(", ");
            sb.Append(i < ActLabel.Length ? ActLabel[i] : ((Act)i).ToString());
        }
        if (sb.Length == 0 && ActiveDevice is Joystick j &&
            ((c.parent != null && c.parent == j.hatswitch) || c.name.StartsWith("HatRaw")))
            return "izbornik (d-pad)";
        return sb.ToString();
    }

    static string MappingSummary(InputDevice d)
    {
        var m = GetMapping(d);
        if (m == null) return "";
        var sb = new StringBuilder();
        for (int i = 0; i < m.b.Length; i++)
        {
            sb.Append(i < ActLabel.Length ? ActLabel[i] : ((Act)i).ToString()).Append('=');
            sb.Append(m.b[i] != null ? m.b[i].path : "-").Append("  ");
        }
        return sb.ToString();
    }

    public static void ClearMapping(InputDevice d)
    {
        PlayerPrefs.DeleteKey(PrefsKey(d));
        mappings.Remove(d.deviceId);
    }

    // ------------------------------------------------------------------
    // Vibracija (npr. pri sudaru) - samo kontroleri koje Unity vidi kao Gamepad.
    // UpdateRumble treba zvati svaki frame.
    // ------------------------------------------------------------------
    static float rumbleUntil;

    public static void Rumble(float low, float high, float seconds)
    {
        var g = ActiveDevice as Gamepad;
        if (g == null || Suspended || Time.timeScale <= 0f) return;
        g.SetMotorSpeeds(Mathf.Clamp01(low), Mathf.Clamp01(high));
        rumbleUntil = Time.unscaledTime + seconds;
    }

    public static void UpdateRumble()
    {
        if (rumbleUntil <= 0f) return;
        if (Time.unscaledTime >= rumbleUntil || Time.timeScale <= 0f) StopRumble();
    }

    public static void StopRumble()
    {
        rumbleUntil = 0f;
        var g = Gamepad.current;
        if (g != null) g.ResetHaptics();
    }

    // ------------------------------------------------------------------
    // Dijagnostika: u Console ispiše sve kontrolere koje Unity vidi.
    // ------------------------------------------------------------------
    static bool diagnosticsHooked;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void LogDevices()
    {
        foreach (var d in new List<InputDevice>(InputSystem.devices)) PatchDroppedControls(d);
        foreach (var d in InputSystem.devices) LogDevice("uređaj", d);

        var unsupported = new List<UnityEngine.InputSystem.Layouts.InputDeviceDescription>();
        InputSystem.GetUnsupportedDevices(unsupported);
        foreach (var u in unsupported)
            Debug.LogWarning($"[Input] NEPODRŽAN uređaj (Unity ga vidi, ali nema layout): {u.product} | {u.manufacturer} | {u.interfaceName} | {u.deviceClass}");

        if (diagnosticsHooked) return;
        diagnosticsHooked = true;
        InputSystem.onDeviceChange += (d, change) =>
        {
            if (change == InputDeviceChange.Added) pendingPatch.Add(d);
            if (change == InputDeviceChange.Removed) mappings.Remove(d.deviceId);
            if (change == InputDeviceChange.Added || change == InputDeviceChange.Removed ||
                change == InputDeviceChange.Reconnected || change == InputDeviceChange.Disconnected)
                LogDevice(change.ToString(), d);
        };
    }

    // ------------------------------------------------------------------
    // Linux: Unity (SDLDeviceBuilder) tipki joysticka daje ime po Linux kodu, ali poznaje
    // samo ~28 kodova. Tipku s drugim kodom (npr. BTN_DPAD_UP kod GameSira) jednostavno
    // izostavi - podaci o njoj dolaze, ali kontrola ne postoji, pa je ništa ne može pročitati.
    // Ovdje iz opisa uređaja (capabilities) nađemo dijelove stanja koje nijedna kontrola ne
    // pokriva i dodamo ih kao ExtraButtonN / ExtraAxisN (layout override; Unity zatim sam
    // ponovno napravi uređaj).
    // ------------------------------------------------------------------
    [System.Serializable] class SdlFeature { public int featureType, usageHint, featureSize, offset, bit, min, max; }
    [System.Serializable] class SdlDescriptor { public SdlFeature[] controls; }

    static readonly HashSet<string> patchedLayouts = new HashSet<string>();
    static readonly List<InputDevice> pendingPatch = new List<InputDevice>();
    static bool patchHooked;

    static void PatchDroppedControls(InputDevice d)
    {
        if (!patchHooked)
        {
            patchHooked = true;
            // Novi uređaji: krpaj tek nakon obrade ulaza, ne usred onDeviceChange.
            InputSystem.onAfterUpdate += () =>
            {
                if (pendingPatch.Count == 0) return;
                var list = pendingPatch.ToArray();
                pendingPatch.Clear();
                foreach (var p in list)
                    if (p != null && p.added) PatchDroppedControls(p);
            };
        }

        if (!(d is Joystick) || d.description.interfaceName != "Linux") return;
        string caps = d.description.capabilities;
        if (string.IsNullOrEmpty(caps) || patchedLayouts.Contains(d.layout)) return;
        patchedLayouts.Add(d.layout);
        Debug.Log($"[Input] opis uređaja {d.displayName}: {caps}");

        SdlDescriptor desc;
        try { desc = JsonUtility.FromJson<SdlDescriptor>(caps); }
        catch (System.Exception e) { Debug.LogWarning("[Input] opis uređaja se ne da pročitati: " + e.Message); return; }
        if (desc == null || desc.controls == null) return;

        // Bitovi stanja koje već pokriva neka kontrola (relativno na početak uređaja).
        var covered = new HashSet<int>();
        int devBase = (int)d.stateBlock.byteOffset;
        foreach (var c in d.allControls)
        {
            var sb = c.stateBlock;
            if (sb.byteOffset == InputStateBlock.InvalidOffset) continue;
            int start = ((int)sb.byteOffset - devBase) * 8 + (int)sb.bitOffset;
            int size = Mathf.Min((int)sb.sizeInBits, 256);
            for (int b = 0; b < size; b++) covered.Add(start + b);
        }

        var json = new StringBuilder();
        var log = new StringBuilder();
        int added = 0, hatCount = 0;
        foreach (var f in desc.controls)
        {
            string entry;
            bool hatUsage = f.usageHint >= 12 && f.usageHint <= 19;     // SDL Hat0X..Hat3Y
            if (f.featureType == 4 || (f.featureType == 1 && hatUsage))
            {
                // D-pad (hat): Unity ga čita kao 32-bitni INT normaliziran u float, pa se
                // vrijednosti -1/0/+1 zaokruže na 0 i d-pad je uvijek "pušten". Zato uvijek
                // dodamo HatRawX/Y koji čita samo najniži bajt (SBYT) i pretvori ga u -1/0/+1.
                // SBYT: v -> (2v+1)/255; *127.5 -> v+0.5; normalize(-0.5..1.5, nula 0.5) -> v.
                int n = hatUsage ? (f.usageHint - 12) / 2 + 1 : ++hatCount;
                bool isY = hatUsage && (f.usageHint - 12) % 2 == 1;
                string hatName = $"HatRaw{(isY ? "Y" : "X")}{n}";
                if (d.TryGetChildControl(hatName) != null) continue;
                entry = $"{{\"name\":\"{hatName}\",\"layout\":\"Axis\",\"offset\":{f.offset},\"format\":\"SBYT\",\"parameters\":\"scale,scaleFactor=127.5,normalize,normalizeMin=-0.5,normalizeMax=1.5,normalizeZero=0.5,clamp=2,clampMin=-1,clampMax=1{(isY ? ",invert" : "")}\"}}";
            }
            else if (f.featureType == 3)          // tipka
            {
                if (covered.Contains(f.offset * 8 + f.bit)) continue;
                entry = $"{{\"name\":\"ExtraButton{added + 1}\",\"layout\":\"Button\",\"offset\":{f.offset},\"bit\":{f.bit},\"format\":\"BIT\"}}";
            }
            else if (f.featureType == 1)   // os
            {
                if (covered.Contains(f.offset * 8)) continue;
                string scale = "65538";
                entry = $"{{\"name\":\"ExtraAxis{added + 1}\",\"layout\":\"Axis\",\"offset\":{f.offset},\"format\":\"INT\",\"parameters\":\"scale,scaleFactor={scale},clamp=1,clampMin=-1,clampMax=1\"}}";
            }
            else continue;

            if (added > 0) json.Append(',');
            json.Append(entry);
            added++;
            log.Append($" [Extra{added}: tip {f.featureType}, kod {f.usageHint}, offset {f.offset}, bit {f.bit}]");
        }
        if (added == 0)
        {
            Debug.Log($"[Input] {d.displayName}: Unity je napravio kontrole za sve tipke i osi iz opisa.");
            return;
        }

        var name = new StringBuilder("DrivingSimExtra");
        foreach (char ch in d.layout) if (char.IsLetterOrDigit(ch)) name.Append(ch);
        string layoutJson = $"{{\"name\":\"{name}\",\"extend\":\"{d.layout}\",\"controls\":[{json}]}}";
        Debug.Log($"[Input] {d.displayName}: Unity nije napravio {added} kontrola (nepoznati kodovi) - dodajem ih:{log}");
        try
        {
            InputSystem.RegisterLayoutOverride(layoutJson, name.ToString());
            mappings.Clear();   // uređaj je ponovno napravljen - stare kontrole više ne vrijede
        }
        catch (System.Exception e)
        {
            Debug.LogWarning($"[Input] dodavanje kontrola nije uspjelo: {e.Message}\n{layoutJson}");
        }
    }

    static void LogDevice(string what, InputDevice d)
    {
        if (!(d is Gamepad) && !(d is Joystick)) return;
        string kind = d is Gamepad ? "Gamepad" : "Joystick";
        string map = GetMapping(d) != null ? "podešen" : d is Gamepad ? "standardno" : "NIJE podešen (Postavke)";
        Debug.Log($"[Input] {what}: {d.displayName} | {kind} | layout={d.layout} | {map}");
        if (GetMapping(d) != null) Debug.Log($"[Input] podešavanje za {d.displayName}: {MappingSummary(d)}");
        if (d is Joystick)
        {
            var names = new List<string>();
            foreach (var c in d.allControls)
                if (c.children.Count == 0 && !c.synthetic) names.Add(c.path.Substring(d.path.Length + 1));
            Debug.Log($"[Input] kontrole {d.displayName}: {string.Join(", ", names)}");
        }
    }
}
