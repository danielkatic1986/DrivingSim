# DrivingSim – simulator vožnje za istraživanje pažnje i umora vozača

Simulator vožnje autocestom iz perspektive vozača, izrađen u Unityju. Cesta i okoliš generiraju
se proceduralno i beskonačno, a vožnja se odvija u unaprijed definiranim istraživačkim
scenarijima s kritičnim događajima. Svaka vožnja zapisuje se u CSV dnevnik za kasniju analizu
i usklađivanje sa snimkom vozača (DMM sustav).

Stanje: **faza 3 (istraživački scenariji) završena** – `main`, verzija `v1.0-faza3` (tag i GitHub Release s Linux buildom).

## Tehnologije

| | |
|---|---|
| Engine | Unity 6 (6000.3.5f2) |
| Renderiranje | URP (Forward+, Bloom) |
| Ulaz | Unity Input System (tipkovnica, Xbox/PlayStation kontroler, generički joystick) |
| UI | uGUI + TextMeshPro |
| Platforma razvoja | Linux (Nobara) |
| Grafički API (Standalone) | Linux/Windows: Vulkan (primarni) + OpenGL Core (rezerva); macOS: Metal |

## Pokretanje

### Preuzeti build (bez Unityja)

Linux build objavljen je u GitHub Releaseu **`v1.0-faza3`** (arhiva `DrivingSim-v1.0-faza3-linux.zip`,
rezolucija 1920×1080). Raspakirajte i pokrenite `./DrivingSim.x86_64`. Build je napravljen s
Unityjem 6000.3.5f2 i na Linuxu se pokreće na Vulkanu (ako Vulkan nije dostupan, prelazi na
OpenGL Core). Mac build se dodaje u isti release kad bude potvrđen.

### Iz Unityja

1. Otvoriti mapu projekta u Unity Hubu (verzija 6000.3.5f2).
2. Scene su `Assets/Scenes/MainMenu.unity` (indeks 0) i `Assets/Scenes/SampleScene.unity` (vožnja).
   Play u Editoru uvijek kreće od glavnog izbornika (`Assets/Editor/PlayFromMainMenu.cs`,
   prekidač u izborniku *DrivingSim*).
3. Glavni izbornik: **Vozi → odabir scenarija → Uvjeti vožnje (oznaka ispitanika, doba dana, vrijeme) → Kreni**.
   Oznaka ispitanika (npr. `P07`) može se zadati i argumentom `-ispitanik P07`; ne pamti se između pokretanja.
4. FPS je ograničen na 60 (VSync isključen). Argument `-fps 0` uklanja ograničenje, `-fps N` ga mijenja.
5. Automatski test vraćanja na cestu: argument `-testvracanje` (učita zahtjevni scenarij, provjeri
   vraćanje tipkom R i nakon pada ispod ceste, rezultat u `SessionLogs/test_vracanje.txt`, pa se zatvori).
   Ostavlja dnevnik vožnje i redak „prekinuto” u `mjerenja.csv`, pa ga ne pokretati usred službenog testiranja.

## Build

Build se radi iz Unityja (6000.3.5f2) ili batch naredbom:

```bash
Unity -batchmode -nographics -quit -projectPath . \
  -buildTarget StandaloneLinux64 -buildLinux64Player "$PWD/Build/Linux/DrivingSim.x86_64" \
  -logFile "$PWD/Logs/build-linux.log"
```

(`Unity` je putanja do Unity Editora 6000.3.5f2, npr. `~/Unity/Hub/Editor/6000.3.5f2/Editor/Unity`.)

Standalone grafički API-ji postavljeni su u `ProjectSettings/ProjectSettings.asset`
(`Metal` + `Vulkan` + `OpenGL Core`): na Linuxu i Windowsima Unity odabire Vulkan, a na macOS-u
Metal. Mapa `Build/` je u `.gitignore` – build se dijeli kroz GitHub Release, ne kroz git.

## Kontrole

| Radnja | Tipkovnica | Kontroler |
|---|---|---|
| Gas | W | RT / R2 |
| Kočnica / rikverc | S | LT / L2 |
| Puna kočnica | Space | X / Kvadrat |
| Ručna kočnica | Shift | B / Krug |
| Volan | A / D | lijeva palica |
| Pogled lijevo / desno | Q / E | desna palica |
| Vraćanje na cestu | R | Y / Trokut |
| Način svjetala (AUTO / upaljena / ugašena) | H | Select / Share |
| Duga svjetla | G | R3 |
| Truba | T | L3 |
| Pauza | Esc | Start / Options |
| Natrag u izborniku | Backspace | B / Krug |
| Snimka zaslona | F12 | – |
| Podešavanje kontrolera | F1 | – |
| Sljedeći kritični događaj odmah (samo Editor / development build) | F5 | – |

Kontroleri koje Unity prepozna kao Gamepad rade odmah. Ostali (npr. GameSir na Linuxu) se
podese jednom u igri: **Postavke → Podesi kontroler** ili **Promijeni jednu tipku**. Postavke
se spremaju po modelu kontrolera.

## Scenariji

Definirani u `Assets/Scripts/ScenarioCatalog.cs`. Isti scenarij uvijek daje istu cestu i iste
kritične događaje na istim udaljenostima.

| Scenarij | Trajanje | Promet | Seed ceste | Zavoji | Kritični događaji |
|---|---|---|---|---|---|
| Trening | 5 min | slab (6 vozila) | 101 | standardno | nema – vođeni zadaci, zatim slobodna vožnja |
| Zahtjevna vožnja | 12 min | gust (26 vozila) | 202 | češći (0.03) | 8, od 1,2 km svakih 1,6–2,6 km |
| Monotona vožnja | 25 min | slab (6 vozila) | 303 | rijetki (0.006) | 4, od 10 km svakih 8–10 km |

Doba dana (dan / noć / izmjena) i vrijeme (vedro / magla) biraju se prije svake vožnje.

### Kritični događaji (`CriticalEventManager.cs`)

| Vrsta | Opis |
|---|---|
| `naglo_kocenje` | vozilo ispred u traci igrača naglo koči (7,5 m/s²) do 30 km/h |
| `ulazak_u_traku` | vozilo iz susjedne trake ulazi ispred igrača, sporije od njega |
| `prepreka` | izgubljeni teret (paleta i kutije) pojavi se u traci igrača, TTC ≈ 4 s |
| `tunel_zatvoren` | nesreća u tunelu: semafor na ulazu žuto → crveno, promet staje, nakon čekanja zeleno |

Vrste se izmjenjuju tako da se u svakoj skupini od četiri događaja pojavi svaka vrsta, a
redoslijed određuje seed. Događaj počinje tek kad su uvjeti usporedivi (igrač vozi barem
50 km/h u desnom kolniku, nije upravo imao sudar, prošlo je barem 20 s od prethodnog
događaja). Bilježe se reakcije vozača (kočenje, otpuštanje gasa, skretanje, truba) i vrijeme
reakcije, najmanji razmak, najmanji TTC i je li došlo do sudara.

## Arhitektura

```
MainMenu (scena)                     SampleScene (scena)
 ├─ MainMenu / ScenarioPanel          ├─ HighwayGenerator ── RoadSigns, TunnelSignal
 ├─ SettingsPanel / ControllerSetup   ├─ Car (prefab)
 └─ GameSettings, ScenarioCatalog     │   ├─ CarController ── Drivetrain, DriverInput
        (PlayerPrefs)                 │   ├─ Cockpit, InstrumentCluster, NavScreen, CarMirror
                                      │   └─ CarAudio, Headlights, CabinFillLight
                                      ├─ TrafficManager ── TrafficVehicle, TrafficCarFactory
                                      ├─ ScenarioManager ── SpeedMonitor, CriticalEventManager,
                                      │                     TrainingGuide, SessionLog
                                      ├─ TimeOfDay, FloatingOrigin
                                      └─ PauseMenu, StatsPanel
```

| Mapa / datoteka | Uloga |
|---|---|
| `Scripts/HighwayGenerator.cs` | proceduralna autocesta 2+2 s tunelima, ogradama, okolišem (kuće, drveće), znakovima i ograničenjima brzine |
| `Scripts/RoadSigns.cs`, `TunnelSignal.cs` | prometni znakovi, ploče, semafori i VMS ploča na ulazu u tunel |
| `Scripts/Car/` | vozilo igrača: fizika (`CarController`), pogon s automatskim mjenjačem (`Drivetrain`), ulaz (`DriverInput`), kokpit, instrumenti, navigacija, retrovizori, svjetla, zvuk |
| `Scripts/Traffic/` | promet: stvaranje vozila, praćenje trake, kočenje, promjena trake, truba |
| `Scripts/ScenarioCatalog.cs`, `ScenarioManager.cs` | definicije scenarija; tijek vožnje (uvod, odbrojavanje, vožnja, rezultat) |
| `Scripts/CriticalEventManager.cs`, `CriticalObstacle.cs` | kritični događaji i mjerenje reakcija |
| `Scripts/SpeedMonitor.cs` | praćenje prekoračenja brzine |
| `Scripts/TrainingGuide.cs` | vođeni trening (zadaci na vrhu ekrana) |
| `Scripts/SessionLog.cs` | CSV dnevnik vožnje |
| `Scripts/GameSettings.cs`, `TimeOfDay.cs` | doba dana, vrijeme (magla), vidljivost |
| `Scripts/FloatingOrigin.cs` | pomicanje ishodišta svijeta radi preciznosti na dugim vožnjama |
| `Scripts/UI/` | izbornici, postavke, podešavanje kontrolera, odabir scenarija, statistika |
| `Scripts/WFC/`, `ChunkManager.cs`, `TerrainGenerator.cs`, `Tile*.cs` | raniji generatori (WFC grad, teren) – isključeni, zadržani kao povijest razvoja |

### Proceduralno generiranje ceste

- Putanja autoceste gradi se korak po korak iz `System.Random(seed)`: povremena blaga
  skretanja lijevo/desno i tuneli. Isti seed daje istu cestu.
- Cesta se gradi u odsječcima (chunk, 125 m) oko vozila do udaljenosti 400 m; daleki
  odsječci se brišu, pa je ruta beskonačna uz stalnu potrošnju memorije.
- Okoliš (kuće, drveće) postavlja se iz hasha indeksa odsječka i ne ovisi o seedu ceste.
- Ograničenja brzine izračunavaju se iz geometrije: 130 km/h općenito, 110 km/h oko zavoja,
  100 km/h oko tunela; bliske zone se spajaju kako se ograničenje ne bi stalno mijenjalo.
- Seedovi scenarija provjereni su simulacijom putanje izvan Unityja (isti generator slučajnih
  brojeva u .NET-u) – cesta se ne presijeca sama sa sobom do 15 / 40 / 80 km.
- `FloatingOrigin` vraća cijelu scenu prema ishodištu kad se auto udalji više od 500 m, čime
  se izbjegava treperenje geometrije zbog float preciznosti na dugim vožnjama.

## Dnevnik vožnje

Svaka vožnja zapisuje se u jednu CSV datoteku:

- u Editoru: `<projekt>/SessionLogs/voznja_GGGGMMDD_HHMMSS.csv` (s oznakom ispitanika: `voznja_P07_GGGGMMDD_HHMMSS.csv`;
  ime datoteke bez nastavka je oznaka sesije)
- u buildu: `<persistentDataPath>/SessionLogs/` (na Linuxu `~/.config/unity3d/<tvrtka>/DrivingSim/SessionLogs/`)

Stupci: `t_ms, sat, dogadaj, brzina_kmh, ogranicenje_kmh, put_m, detalji`

- `t_ms` – milisekunde od početka vožnje; `sat` – sat računala s milisekundama (za
  usklađivanje sa snimkom vozača i drugim uređajima)
- `detalji` – dodatni podaci u obliku `kljuc=vrijednost; kljuc=vrijednost`

| Skupina | Događaji |
|---|---|
| Vožnja | `pocetak` (scenarij, oznaka sesije i ispitanika, seedovi, promet, doba dana, vrijeme, raspored događaja, verzija), `kraj` (sažetak), `ogranicenje`, `prekoracenje_pocetak` / `_kraj`, `sudar`, `udarac_ograda`, `vracanje`, `svjetla`, `duga`, `snimka_zaslona`, `pauza`, `nastavak` (trajanje pauze) |
| Truba | `truba`, `truba_kraj`, `truba_vozilu`, `truba_vozila` |
| Kritični događaji | `kd_pocetak`, `kd_reakcija`, `kd_kraj`, `kd_preskocen`; za tunel i `semafor_crveno`, `prolaz_na_crveno`, `zaustavljen`, `semafor_zeleno` |
| Trening | `trening_korak`, `trening_vodjeni_kraj` |

Svaki redak se odmah zapisuje na disk, pa podaci ostaju i ako se igra sruši. Dnevnici i
snimke zaslona (`Screenshots/`) nisu u repozitoriju.

Ocjena na kraju vožnje: 100 − 15 · sudari − 10 · vraćanja na cestu − 5 · prekoračenja brzine.

## Faze razvoja

| Faza | Razdoblje | Sadržaj | Stanje |
|---|---|---|---|
| 1 | do 31. 10. 2026. | vožnja iz prvog lica, kokpit, osnovna instrumentna ploča | gotovo |
| 2 | 1.–30. 11. 2026. | stabilna fizika, promet, trake, zvuk, početak i kraj scenarija, retrovizori, znakovi, noć | gotovo (`main`) |
| 3 | 1.–20. 12. 2026. | zahtjevni i monotoni scenarij, 4 vrste kritičnih događaja, dan/noć, magla, dnevnik, vrijeme reakcije, razine prometa, sudar i reset, trening, rezultat | gotovo (`main`, `v1.0-faza3`) |

### Poznata ograničenja i otvoreno

- Raspored ostalih vozila u prometu ovisi i o načinu vožnje igrača (trenutak pojave), pa nije
  potpuno jednak u svakoj vožnji. Kritični događaji jesu – vezani su uz prijeđeni put.
- `t_ms` teče i tijekom pauze (kao sat računala); pauze se bilježe kao `pauza` / `nastavak`.
- Nema kontinuirane telemetrije (npr. 20 Hz). FPS i vrijeme generiranja ceste mjeri
  `Scripts/Testing/PerfMeter.cs` u `SessionLogs/mjerenja.csv` (F8 u izborniku = test 30 cesta).
- Nema provjere preklapanja kuća u unutarnjem dijelu zavoja.
- Distrakcija i kiša (poželjno) nisu napravljene.
- Linux build je objavljen (`v1.0-faza3`); Mac build još nije priložen releaseu.
