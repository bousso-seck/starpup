using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

// STARPUP — One drop-in pause menu for SampleScene and Level2.
// No new scene, prefab, art, sound, package, or button connections needed.
[DefaultExecutionOrder(-1000)]
[DisallowMultipleComponent]
public class PauseMenuManager : MonoBehaviour
{
    public static PauseMenuManager Instance { get; private set; }
    [HideInInspector] public string pauseScene = "ExitMenu"; // Legacy Inspector reference; not loaded.
    public string levelSelectScene = "LevelSelect";
    public string mainMenuScene = "MainMenu";
    [Range(0f, 1f)] public float menuSoundVolume = 0.55f;
    public bool IsPaused => phase != Phase.Running;

    private enum Phase { Running, Open, Confirming, Closing, Leaving }
    private Phase phase;
    private Scene levelScene;
    private Canvas overlay;
    private CanvasGroup menuGroup;
    private RectTransform design;
    private readonly List<Texture2D> pixelTextures = new List<Texture2D>();
    private AudioSource menuAudio;
    private AudioClip selectClip, confirmClip;
    private Texture2D gradientTexture;
    private Sprite gradientSprite;
    private int selected;
    private float alpha, actionAt;
    private int pendingAction;
    private int lastDirection;
    private float repeatAt;
    private Vector2 lastMouse;
    private bool escapeWasHeld;
    private bool optionsWasHeld;
    private readonly List<MonoBehaviour> suspended = new List<MonoBehaviour>();
    private readonly List<Canvas> hiddenCanvases = new List<Canvas>();

    // The yellow/red/cream palette and notebook grid are inspired by Starpup's pitch slides.
    private readonly Color ink = new Color32(25, 27, 35, 255);
    private readonly Color panel = new Color32(38, 53, 70, 244);
    private readonly Color pale = new Color32(255, 248, 223, 255);
    private readonly Color muted = new Color32(77, 93, 109, 255);
    private readonly Color red = new Color32(199, 47, 39, 255);
    private readonly Color blue = new Color32(53, 101, 145, 255);
    private readonly Color gold = new Color32(255, 220, 53, 255);
    private readonly Color orange = new Color32(255, 154, 49, 255);

    private class MenuItem
    {
        public RectTransform root;
        public Image body, accent, border;
        public Graphic number, title, subtitle, arrow;
        public Vector2 home;
    }
    private readonly MenuItem[] items = new MenuItem[4];

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetSession()
    {
        Instance = null;
        SceneManager.sceneLoaded -= OnGameplaySceneLoaded;
    }

    // Install even when the old scene's PauseMenuManager GameObject is disabled,
    // missing, or has a broken reference. No scene changes are needed.
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void InstallOnPlay()
    {
        SceneManager.sceneLoaded -= OnGameplaySceneLoaded;
        SceneManager.sceneLoaded += OnGameplaySceneLoaded;
        InstallForScene(SceneManager.GetActiveScene());
    }

    static void OnGameplaySceneLoaded(Scene scene, LoadSceneMode mode)
    {
        InstallForScene(scene);
    }

    static bool IsGameplayScene(Scene scene)
    {
        return scene.IsValid() && scene.isLoaded &&
            (string.Equals(scene.name, "SampleScene", StringComparison.OrdinalIgnoreCase) ||
             string.Equals(scene.name, "Level1", StringComparison.OrdinalIgnoreCase) ||
             string.Equals(scene.name, "Level2", StringComparison.OrdinalIgnoreCase));
    }

    static void InstallForScene(Scene scene)
    {
        if (!IsGameplayScene(scene)) return;
        if (Instance != null && Instance.isActiveAndEnabled &&
            Instance.gameObject.scene == scene)
        {
            Instance.HideOldPauseButton();
            return;
        }

        // Awake may already have run on a disabled manager. Do not let that stale
        // singleton prevent the new runtime component from initializing.
        Instance = null;
        foreach (PauseMenuManager manager in FindObjectsByType<PauseMenuManager>(
            FindObjectsInactive.Include, FindObjectsSortMode.None))
        {
            if (manager.gameObject.scene != scene || !manager.isActiveAndEnabled) continue;
            Instance = manager;
            manager.levelScene = scene;
            manager.HideOldPauseButton();
            return;
        }

        GameObject go = new GameObject("Starpup Pause Manager (Runtime)");
        SceneManager.MoveGameObjectToScene(go, scene);
        go.AddComponent<PauseMenuManager>();
    }

    void Awake()
    {
        if (Instance != null && Instance != this && Instance.isActiveAndEnabled)
        {
            Destroy(this);
            return;
        }
        Instance = this;
        levelScene = gameObject.scene;
    }

    void Start()
    {
        HideOldPauseButton();
        Debug.Log("[Starpup Pause] Ready in " + levelScene.name + " - Esc / Options.", this);
        StartCoroutine(HideLateHud());
    }

    IEnumerator HideLateHud()
    {
        // Covers HUD widgets instantiated by other Start methods.
        yield return null;
        HideOldPauseButton();
        yield return new WaitForSecondsRealtime(0.75f);
        HideOldPauseButton();
    }

    void Update()
    {
        if (Instance != this) return;
        Keyboard kb = Keyboard.current;
        Gamepad pad = Gamepad.current;
        // Edge detection also works if the Input System's pressed-this-frame
        // signal is missed (for example, after an editor focus change).
        bool escapeHeld = kb != null && kb.escapeKey.isPressed;
        bool optionsHeld = pad != null && pad.startButton.isPressed;
        bool pausePressed = (kb != null && kb.escapeKey.wasPressedThisFrame)
                         || (pad != null && pad.startButton.wasPressedThisFrame)
                         || (escapeHeld && !escapeWasHeld)
                         || (optionsHeld && !optionsWasHeld);
#if ENABLE_LEGACY_INPUT_MANAGER
        pausePressed |= Input.GetKeyDown(KeyCode.Escape);
#endif
        escapeWasHeld = escapeHeld;
        optionsWasHeld = optionsHeld;

        if (phase == Phase.Running)
        {
            if (pausePressed) PauseGame();
            return;
        }

        Time.timeScale = 0f;
        float dt = Time.unscaledDeltaTime;
        alpha = Mathf.MoveTowards(alpha, phase == Phase.Closing ? 0f : 1f, dt * 7.5f);
        if (menuGroup != null) menuGroup.alpha = alpha;
        AnimateButtons(dt);

        if (phase == Phase.Closing)
        {
            if (alpha <= 0.001f) ReturnToGame();
            return;
        }
        if (phase == Phase.Confirming)
        {
            if (Time.unscaledTime >= actionAt) ExecuteAction();
            return;
        }
        if (phase != Phase.Open) return;

        if (pausePressed || (pad != null && pad.buttonEast.wasPressedThisFrame))
        {
            ResumeGame();
            return;
        }

        // D-pad, left stick, W/S, or the arrow keys. Holding a direction repeats.
        int direction = 0;
        if (kb != null)
        {
            if (kb.upArrowKey.isPressed || kb.wKey.isPressed) direction--;
            if (kb.downArrowKey.isPressed || kb.sKey.isPressed) direction++;
        }
        if (pad != null)
        {
            float stick = pad.leftStick.y.ReadValue();
            if (pad.dpad.up.isPressed || stick > 0.55f) direction = -1;
            if (pad.dpad.down.isPressed || stick < -0.55f) direction = 1;
        }
        direction = Mathf.Clamp(direction, -1, 1);
        if (direction != 0 && (direction != lastDirection || Time.unscaledTime >= repeatAt))
        {
            SetSelected((selected + direction + items.Length) % items.Length, true);
            repeatAt = Time.unscaledTime + (direction != lastDirection ? 0.34f : 0.14f);
        }
        lastDirection = direction;

        Mouse mouse = Mouse.current;
        if (mouse != null)
        {
            Vector2 pos = mouse.position.ReadValue();
            int hover = FindHovered(pos);
            if ((pos - lastMouse).sqrMagnitude > 1f && hover >= 0)
                SetSelected(hover, true);
            lastMouse = pos;
            if (mouse.leftButton.wasPressedThisFrame && hover >= 0)
            {
                SetSelected(hover, false);
                Confirm(hover);
                return;
            }
        }

        bool submit = (kb != null && (kb.enterKey.wasPressedThisFrame ||
                       kb.numpadEnterKey.wasPressedThisFrame || kb.spaceKey.wasPressedThisFrame))
                   || (pad != null && pad.buttonSouth.wasPressedThisFrame);
        if (submit) Confirm(selected);
    }

    void LateUpdate()
    {
        // The existing GameFeel script can reset timeScale after a hit-stop.
        // It must not unpause the level while our menu is open.
        if (Instance == this && IsPaused) Time.timeScale = 0f;
    }

    void HideOldPauseButton()
    {
        foreach (Button b in FindObjectsByType<Button>(FindObjectsInactive.Include, FindObjectsSortMode.None))
        {
            if (b.gameObject.scene != levelScene) continue;
            string n = b.gameObject.name.Replace(" ", "").Replace("_", "").ToLowerInvariant();
            bool oldPause = n.Contains("pausebutton") || n == "pause" || n == "pausehud";

            // The original HUD button may have been renamed Door, or copied
            // from another UI. Detect both UI label systems and its old method.
            foreach (Text label in b.GetComponentsInChildren<Text>(true))
                if (string.Equals(label.text?.Trim(), "Pause", StringComparison.OrdinalIgnoreCase))
                    oldPause = true;
            foreach (TMPro.TMP_Text label in b.GetComponentsInChildren<TMPro.TMP_Text>(true))
                if (string.Equals(label.text?.Trim(), "Pause", StringComparison.OrdinalIgnoreCase))
                    oldPause = true;
            for (int i = 0; i < b.onClick.GetPersistentEventCount(); i++)
                if (b.onClick.GetPersistentMethodName(i) == "PauseGame")
                    oldPause = true;

            if (!oldPause) continue;

            // Avoid disabling the manager if someone placed it on the HUD object.
            if (transform == b.transform || transform.IsChildOf(b.transform))
            {
                b.interactable = false;
                b.enabled = false;
                foreach (Graphic graphic in b.GetComponentsInChildren<Graphic>(true))
                    graphic.enabled = false;
            }
            else b.gameObject.SetActive(false);
        }

        // Some HUD versions show only a Text/TMP label, without a Button.
        // Hide that exact label only; do not disable the entire canvas.
        foreach (Text label in FindObjectsByType<Text>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            if (label.gameObject.scene == levelScene &&
                string.Equals(label.text?.Trim(), "Pause", StringComparison.OrdinalIgnoreCase))
                label.enabled = false;
        foreach (TMPro.TMP_Text label in FindObjectsByType<TMPro.TMP_Text>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            if (label.gameObject.scene == levelScene &&
                string.Equals(label.text?.Trim(), "Pause", StringComparison.OrdinalIgnoreCase))
                label.enabled = false;
    }

    public void PauseGame()
    {
        if (phase != Phase.Running) return;
        // Escape still cancels a real running guitar duel. A disabled or stale
        // minigame component left in the scene cannot block the pause shortcut.
        foreach (GuitarMinigame duel in FindObjectsByType<GuitarMinigame>(FindObjectsSortMode.None))
            if (duel.isActiveAndEnabled &&
                (Time.timeScale <= 0f || duel.gameObject.name == "Active Guitar Duel"))
                return;

        phase = Phase.Open;
        Time.timeScale = 0f;
        SuspendWorld();
        try
        {
            if (overlay == null) BuildMenu();
        }
        catch (Exception e)
        {
            Debug.LogException(e, this);
            if (overlay != null) Destroy(overlay.gameObject);
            overlay = null;
            ReturnToGame();
            return;
        }
        overlay.gameObject.SetActive(true);
        selected = 0;
        lastDirection = 0;
        repeatAt = 0f;
        lastMouse = Mouse.current != null ? Mouse.current.position.ReadValue() : Vector2.zero;
        alpha = 0f;
        menuGroup.alpha = 0f;
        AnimateButtons(1f);
        PlaySound(selectClip);
    }

    public void ResumeGame() { if (phase == Phase.Open) Confirm(0); }
    public void GoToLevelSelect() { if (phase == Phase.Open) Confirm(1); }
    public void GoToMainMenu() { if (phase == Phase.Open) Confirm(2); }
    public void ExitGame() { if (phase == Phase.Open) Confirm(3); }

    void Confirm(int action)
    {
        if (phase != Phase.Open) return;
        selected = action;
        pendingAction = action;
        phase = Phase.Confirming;
        actionAt = Time.unscaledTime + 0.19f;
        PlaySound(confirmClip);
    }

    void ExecuteAction()
    {
        if (pendingAction == 0)
        {
            phase = Phase.Closing;
        }
        else if (pendingAction == 1 || pendingAction == 2)
        {
            string destination = pendingAction == 1 ? levelSelectScene : mainMenuScene;
            if (!Application.CanStreamedLevelBeLoaded(destination))
            {
                Debug.LogError("Add " + destination + " to the active Build Profiles scene list.", this);
                phase = Phase.Open;
                return;
            }

            phase = Phase.Leaving;
            AsyncOperation load = null;
            try { load = SceneManager.LoadSceneAsync(destination, LoadSceneMode.Single); }
            catch (Exception e) { Debug.LogException(e, this); }
            if (load == null) phase = Phase.Open;
        }
        else
        {
            phase = Phase.Leaving;
#if UNITY_EDITOR
            UnityEditor.EditorApplication.isPlaying = false;
#else
            Application.Quit();
#endif
        }
    }

    void SetSelected(int index, bool playSound)
    {
        if (selected == index) return;
        selected = index;
        if (playSound) PlaySound(selectClip);
    }

    int FindHovered(Vector2 screenPoint)
    {
        for (int i = 0; i < items.Length; i++)
            if (items[i] != null && RectTransformUtility.RectangleContainsScreenPoint(items[i].root, screenPoint, null))
                return i;
        return -1;
    }

    void AnimateButtons(float dt)
    {
        float t = 1f - Mathf.Exp(-18f * dt);
        for (int i = 0; i < items.Length; i++)
        {
            MenuItem item = items[i];
            if (item == null) continue;
            bool active = i == selected;
            bool pressed = active && phase == Phase.Confirming;
            // Chunky cabinet-button motion: selected shifts forward; held compresses.
            float scale = pressed ? 0.95f : active ? 1.035f : 1f;
            Vector2 position = item.home + new Vector2(active ? 12f : 0f, pressed ? -8f : 0f);
            item.root.anchoredPosition = Vector2.Lerp(item.root.anchoredPosition, position, t);
            item.root.localScale = Vector3.Lerp(item.root.localScale, Vector3.one * scale, t);
            item.body.color = Color.Lerp(item.body.color, pressed ? orange : active ? gold : pale, t);
            item.accent.color = Color.Lerp(item.accent.color, active ? red : blue, t);
            item.border.color = Color.Lerp(item.border.color, active ? red : ink, t);
            item.title.color = Color.Lerp(item.title.color, ink, t);
            item.number.color = Color.Lerp(item.number.color, pale, t);
            item.subtitle.color = Color.Lerp(item.subtitle.color, ink, t);
            item.arrow.color = Color.Lerp(item.arrow.color, active ? red : muted, t);
        }
    }

    void BuildMenu()
    {
        GameObject root = new GameObject("Starpup Pause Overlay", typeof(RectTransform),
            typeof(Canvas), typeof(CanvasScaler), typeof(CanvasGroup));
        SceneManager.MoveGameObjectToScene(root, levelScene);
        overlay = root.GetComponent<Canvas>();
        overlay.renderMode = RenderMode.ScreenSpaceOverlay;
        overlay.sortingOrder = 32760;
        CanvasScaler scaler = root.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.Expand;
        menuGroup = root.GetComponent<CanvasGroup>();
        menuGroup.interactable = false; // Direct Input System navigation, no duplicate UI events.
        menuGroup.blocksRaycasts = false;

        RectTransform canvasRect = root.GetComponent<RectTransform>();
        Image background = StretchImage(canvasRect, "Original pixel street background", Color.white);
        background.sprite = MakePixelStreet();
        background.type = Image.Type.Simple;

        // The original ExitMenu street art is embedded below, behind the unchanged pixel UI.
        // A centered reference layout fits 16:9, ultrawide and 4:3 without clipping.
        design = NewRect(canvasRect, "1920 x 1080 composition");
        design.anchorMin = design.anchorMax = new Vector2(0.5f, 0.5f);
        design.pivot = new Vector2(0.5f, 0.5f);
        design.sizeDelta = new Vector2(1920, 1080);
        design.anchoredPosition = Vector2.zero;

        // Bold arcade title strip. The original pause-menu street remains visible in the margins.
        RectImage(design, "Header shadow", 96, 76, 1740, 92, new Color32(9, 13, 22, 190));
        RectImage(design, "Header", 85, 64, 1740, 92, ink);
        RectImage(design, "Header gold edge", 85, 64, 1740, 8, gold);
        Star(design, 128, 112, 42, gold);
        Label(design, "Brand", 178, 86, 1060, 57, "STARPUP / STARCRASHERS", 34, FontStyle.Bold, gold);
        Label(design, "Pause label", 1300, 86, 470, 57, "PAUSE MENU", 30, FontStyle.Bold, pale, TextAnchor.MiddleRight);

        // School notebook page: stepped corners, graph paper, red margin, sticker.
        PixelPanel(design, 85, 196, 790, 683, pale, ink);
        for (int i = 0; i < 19; i++)
            RectImage(design, "Notebook grid x", 101 + i * 40, 211, 2, 650, new Color32(109, 163, 197, 68));
        for (int i = 0; i < 17; i++)
            RectImage(design, "Notebook grid y", 101, 211 + i * 40, 752, 2, new Color32(109, 163, 197, 68));
        RectImage(design, "Red notebook margin", 124, 211, 4, 650, new Color32(199, 47, 39, 145));

        // A chunky black title sticker with golden pixel lettering.
        PixelPanel(design, 145, 252, 684, 174, ink, red);
        Label(design, "Title shadow", 169, 278, 638, 132, "PAUSED!", 112, FontStyle.Bold, red, TextAnchor.MiddleCenter);
        Label(design, "Title", 161, 269, 638, 132, "PAUSED!", 112, FontStyle.Bold, gold, TextAnchor.MiddleCenter);
        Star(design, 800, 231, 45, orange);
        Star(design, 830, 454, 25, red);

        string route = levelScene.name == "SampleScene" ? "01" : levelScene.name == "Level2" ? "02" : "";
        string routeLabel = route == "" ? "ON THE WAY TO SCHOOL" : "ROUTE " + route + " / SCHOOL BOUND";
        Label(design, "Route", 154, 453, 650, 40, routeLabel, 27, FontStyle.Bold, red);
        Label(design, "Tagline", 154, 507, 650, 65, "BREATHER TIME!", 42, FontStyle.Bold, ink);
        Label(design, "Pause message", 154, 581, 640, 79,
            "THE CITY CAN WAIT.\nKEEP ROCKING WHEN YOU'RE READY!", 22, FontStyle.Normal, ink);

        // Pixel spirit mascot and a little blocky guitar waveform.
        DrawSpirit(design, 655, 693, 142);
        Star(design, 642, 690, 26, orange);
        Star(design, 810, 701, 20, red);
        RectImage(design, "Signal strip", 154, 702, 452, 99, ink);
        int[] wave = { 2, 4, 7, 4, 2, 6, 8, 4, 3, 1, 5, 7, 3, 5, 1, 4 };
        for (int i = 0; i < wave.Length; i++)
        {
            float h = wave[i] * 10;
            RectImage(design, "Pixel waveform", 167 + i * 27, 751 - h / 2, 17, h, i % 4 == 0 ? orange : gold);
        }
        Label(design, "Signal caption", 154, 811, 470, 37,
            "HOLD THE BEAT!", 22, FontStyle.Bold, red);

        // Four arcade choices with raised pixel bevels and big black lettering.
        PixelPanel(design, 930, 196, 895, 683, panel, ink);
        Label(design, "Menu heading", 986, 214, 755, 47, "SELECT AN OPTION", 27, FontStyle.Bold, pale);
        items[0] = MakeItem("01", "RESUME", "BACK TO THE STREETS", 985, 270);
        items[1] = MakeItem("02", "LEVEL SELECT", "CHOOSE ANOTHER ROUTE", 985, 416);
        items[2] = MakeItem("03", "MAIN MENU", "RETURN TO TITLE SCREEN", 985, 562);
        items[3] = MakeItem("04", "EXIT GAME", "LEAVE STARPUP", 985, 708);

        RectImage(design, "Footer shadow", 96, 928, 1740, 105, new Color32(9, 13, 22, 190));
        RectImage(design, "Footer", 85, 916, 1740, 105, ink);
        RectImage(design, "Footer yellow edge", 85, 916, 1740, 6, gold);
        Label(design, "Keyboard title", 124, 935, 800, 30, "KEYBOARD", 21, FontStyle.Bold, gold);
        Label(design, "Keyboard guide", 124, 970, 800, 32,
            "W/S OR ARROWS | ENTER | ESC", 21, FontStyle.Bold, pale);
        Label(design, "Controller title", 998, 935, 770, 30, "CONTROLLER", 21, FontStyle.Bold, gold);
        Label(design, "Controller guide", 998, 970, 770, 32,
            "D-PAD/STICK | X/A | OPTIONS", 21, FontStyle.Bold, pale);

        menuAudio = root.AddComponent<AudioSource>();
        menuAudio.playOnAwake = false;
        menuAudio.loop = false;
        menuAudio.spatialBlend = 0f;
        menuAudio.ignoreListenerPause = true;
        selectClip = MakePluck("Starpup - menu move", new float[] { 659.25f }, 0.085f);
        confirmClip = MakePluck("Starpup - menu confirm", new float[] { 440f, 659.25f, 880f }, 0.19f);
    }

    MenuItem MakeItem(string number, string title, string sub, float x, float y)
    {
        RectTransform r = NewRect(design, title + " button");
        r.anchorMin = r.anchorMax = new Vector2(0f, 1f);
        r.pivot = new Vector2(0.5f, 0.5f);
        r.sizeDelta = new Vector2(760, 124);
        r.anchoredPosition = new Vector2(x + 380, -y - 62);

        RectImage(r, "Pixel drop shadow", 10, 13, 760, 124, new Color32(4, 8, 18, 210));
        Image border = RectImage(r, "Thick border", 0, 0, 760, 124, ink);
        Image body = RectImage(r, "Face", 6, 6, 748, 112, pale);
        RectImage(r, "Top bevel", 12, 12, 736, 6, new Color32(255, 255, 255, 175));
        RectImage(r, "Bottom bevel", 12, 106, 736, 6, new Color32(26, 27, 35, 80));
        Image accent = RectImage(r, "Index badge", 14, 15, 108, 94, blue);
        Graphic n = Label(r, "Index", 27, 26, 83, 72, number, 38, FontStyle.Bold, pale, TextAnchor.MiddleCenter);
        Graphic t = Label(r, "Button title", 148, 12, 520, 56, title, 42, FontStyle.Bold, ink);
        Graphic subLabel = Label(r, "Button description", 150, 69, 520, 34, sub, 22, FontStyle.Normal, ink);
        Graphic arrow = Label(r, "Arrow", 680, 34, 56, 56, ">", 40, FontStyle.Bold, red, TextAnchor.MiddleCenter);
        return new MenuItem { root = r, body = body, accent = accent, border = border,
            number = n, title = t, subtitle = subLabel, arrow = arrow, home = r.anchoredPosition };
    }

    RectTransform NewRect(Transform parent, string name)
    {
        GameObject go = new GameObject(name, typeof(RectTransform));
        go.transform.SetParent(parent, false);
        return go.GetComponent<RectTransform>();
    }

    RectTransform Place(Transform parent, string name, float x, float y, float w, float h)
    {
        RectTransform r = NewRect(parent, name);
        r.anchorMin = r.anchorMax = new Vector2(0, 1);
        r.pivot = new Vector2(0, 1);
        r.anchoredPosition = new Vector2(x, -y);
        r.sizeDelta = new Vector2(w, h);
        return r;
    }

    Image RectImage(Transform parent, string name, float x, float y, float w, float h, Color color)
    {
        Image img = Place(parent, name, x, y, w, h).gameObject.AddComponent<Image>();
        img.color = color;
        img.raycastTarget = false;
        return img;
    }

    Image StretchImage(Transform parent, string name, Color color)
    {
        RectTransform r = NewRect(parent, name);
        r.anchorMin = Vector2.zero; r.anchorMax = Vector2.one;
        r.offsetMin = r.offsetMax = Vector2.zero;
        Image img = r.gameObject.AddComponent<Image>();
        img.color = color;
        img.raycastTarget = false;
        return img;
    }

    // A tiny original 5x7 pixel alphabet. It is baked into textures at runtime so
    // the menu has genuine blocky lettering on Mac and PC with no font imports.
    static readonly Dictionary<char, string> PixelGlyphs = new Dictionary<char, string>
    {
        {'A',"0E11111F111111"}, {'B',"1E11111E11111E"}, {'C',"0F10101010100F"},
        {'D',"1E11111111111E"}, {'E',"1F10101E10101F"}, {'F',"1F10101E101010"},
        {'G',"0E11101711110F"}, {'H',"1111111F111111"}, {'I',"1F04040404041F"},
        {'J',"0702020212120C"}, {'K',"11121418141211"}, {'L',"1010101010101F"},
        {'M',"111B1515111111"}, {'N',"11191513111111"}, {'O',"0E11111111110E"},
        {'P',"1E11111E101010"}, {'Q',"0E11111115120D"}, {'R',"1E11111E141211"},
        {'S',"0F10100E01011E"}, {'T',"1F040404040404"}, {'U',"1111111111110E"},
        {'V',"11111111110A04"}, {'W',"11111115151B11"}, {'X',"11110A040A1111"},
        {'Y',"11110A04040404"}, {'Z',"1F01020408101F"},
        {'0',"0E11131519110E"}, {'1',"040C040404040E"}, {'2',"0E11010204081F"},
        {'3',"1E01010601011E"}, {'4',"02060A121F0202"}, {'5',"1F10101E01011E"},
        {'6',"0E10101E11110E"}, {'7',"1F010204080808"}, {'8',"0E11110E11110E"},
        {'9',"0E11110F01010E"},
        {'!',"04040404040004"}, {'?', "0E110204040004"}, {'.',"00000000000004"},
        {',',"00000000000408"}, {':',"00040400040400"}, {'/',"01010204081010"},
        {'-',"0000001F000000"}, {'+', "0004041F040400"}, {'|',"04040404040404"},
        {'>',"10080402040810"}, {'<',"01020408040201"}, {'\'',"04040800000000"},
        {' ',"00000000000000"}
    };

    Graphic Label(Transform parent, string name, float x, float y, float w, float h,
        string value, int size, FontStyle style, Color color, TextAnchor align = TextAnchor.MiddleLeft)
    {
        string[] lines = value.ToUpperInvariant().Split('\n');
        int maxChars = 1;
        foreach (string line in lines) maxChars = Mathf.Max(maxChars, line.Length);
        int tw = Mathf.Max(1, maxChars * 6 - 1);
        int th = lines.Length * 9 - 2;
        Color32[] pixels = new Color32[tw * th];

        for (int l = 0; l < lines.Length; l++)
        for (int i = 0; i < lines[l].Length; i++)
        {
            if (!PixelGlyphs.TryGetValue(lines[l][i], out string glyph)) glyph = PixelGlyphs['?'];
            for (int row = 0; row < 7; row++)
            {
                int bits = Convert.ToInt32(glyph.Substring(row * 2, 2), 16);
                for (int col = 0; col < 5; col++)
                    if ((bits & (1 << (4 - col))) != 0)
                        pixels[(th - 1 - l * 9 - row) * tw + i * 6 + col] =
                            new Color32(255, 255, 255, 255);
            }
        }

        Texture2D tex = MakePixelTexture(name, tw, th, pixels);
        float unit = Mathf.Min(size / 7f, Mathf.Min(w / tw, h / th));
        if (unit >= 1f) unit = Mathf.Floor(unit);
        float width = tw * unit;
        float height = th * unit;
        float dx = align == TextAnchor.MiddleCenter ? (w - width) / 2f :
                   align == TextAnchor.MiddleRight ? w - width : 0f;
        RawImage image = Place(parent, name, x + dx, y + (h - height) / 2f, width, height)
            .gameObject.AddComponent<RawImage>();
        image.texture = tex;
        image.color = color;
        image.raycastTarget = false;
        return image;
    }

    Texture2D MakePixelTexture(string name, int w, int h, Color32[] colors)
    {
        Texture2D t = new Texture2D(w, h, TextureFormat.RGBA32, false);
        t.name = name + " pixel art";
        t.filterMode = FilterMode.Point;
        t.wrapMode = TextureWrapMode.Clamp;
        t.SetPixels32(colors);
        t.Apply();
        pixelTextures.Add(t);
        return t;
    }

    void PixelPanel(Transform parent, float x, float y, float w, float h, Color face, Color edge)
    {
        RectImage(parent, "Panel shadow", x + 12, y + 14, w, h, new Color32(7, 12, 20, 180));
        RectImage(parent, "Pixel outline horizontal", x, y + 12, w, h - 24, edge);
        RectImage(parent, "Pixel outline vertical", x + 12, y, w - 24, h, edge);
        RectImage(parent, "Panel face horizontal", x + 6, y + 18, w - 12, h - 36, face);
        RectImage(parent, "Panel face vertical", x + 18, y + 6, w - 36, h - 12, face);
    }

    void Star(Transform parent, float x, float y, float size, Color color)
    {
        string[] rows = { "...#...", "...#...", "..###..", "#######", "..###..", "...#...", "...#..." };
        float unit = size / 7f;
        for (int row = 0; row < 7; row++)
        for (int col = 0; col < 7; col++)
            if (rows[row][col] == '#')
                RectImage(parent, "Pixel star", x - size / 2 + col * unit,
                    y - size / 2 + row * unit, unit, unit, color);
    }

    // A playful original pixel spirit inspired by the character art on your slides.
    void DrawSpirit(Transform parent, float x, float y, float size)
    {
        string[] rows =
        {
            "..##........##..",
            "..###......###..",
            "..####....####..",
            "..############..",
            ".##############.",
            "################",
            "################",
            "###YY######YY###",
            "###YW######WY###",
            "################",
            ".######OO######.",
            "..############..",
            "....RRRRRRRR....",
            "....RRRRRRRRR...",
            ".....##...##RR..",
            "....###...###..."
        };
        int w = rows[0].Length, h = rows.Length;
        Color32[] pixels = new Color32[w * h];
        for (int j = 0; j < h; j++)
        for (int i = 0; i < w; i++)
        {
            char c = rows[j][i];
            pixels[(h - j - 1) * w + i] = c == '#' ? (Color32)ink :
                c == 'Y' ? (Color32)gold : c == 'W' ? new Color32(255, 255, 255, 255) :
                c == 'O' ? (Color32)orange : c == 'R' ? (Color32)red : new Color32(0, 0, 0, 0);
        }
        RawImage image = Place(parent, "Pixel spirit sticker", x, y, size, size).gameObject.AddComponent<RawImage>();
        image.texture = MakePixelTexture("Spooky friend", w, h, pixels);
        image.raycastTarget = false;
    }

    // Exact original pause-menu background extracted from the user's Starpup pitch.
    // Embedded, so no project asset imports, Resources folder, or scene wiring are needed.
    Sprite MakePixelStreet()
    {
        Texture2D original = new Texture2D(2, 2, TextureFormat.RGB24, false);
        original.name = "Original Starpup ExitMenu street";
        bool loaded = ImageConversion.LoadImage(original, Convert.FromBase64String(string.Concat(OriginalStreetJpegChunks)), false);
        if (!loaded)
        {
            Destroy(original);
            Debug.LogWarning("Pause street image could not be decoded.", this);
            gradientTexture = new Texture2D(1, 1, TextureFormat.RGBA32, false);
            gradientTexture.SetPixel(0, 0, new Color32(25, 37, 54, 225));
        }
        else
        {
            // 320x180 is an integer 6x upscale at 1080p, giving a genuinely chunky
            // 8-bit look while retaining the recognizable original shops and street.
            const int w = 320;
            const int h = 180;
            gradientTexture = new Texture2D(w, h, TextureFormat.RGB24, false);
            Color[] pixels = new Color[w * h];
            for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                Color sample = original.GetPixelBilinear((x + 0.5f) / w, (y + 0.5f) / h);
                // Restrict each channel slightly and shade the street just enough
                // for the yellow/cream arcade UI to remain the main focus.
                sample.r = Mathf.Round(sample.r * 31f) / 31f * 0.87f;
                sample.g = Mathf.Round(sample.g * 31f) / 31f * 0.87f;
                sample.b = Mathf.Round(sample.b * 31f) / 31f * 0.87f;
                sample.a = 1f;
                pixels[y * w + x] = sample;
            }
            gradientTexture.SetPixels(pixels);
            Destroy(original);
        }
        gradientTexture.name = "Starpup 8-bit original pause street";
        gradientTexture.filterMode = FilterMode.Point;
        gradientTexture.wrapMode = TextureWrapMode.Clamp;
        gradientTexture.Apply(false);
        gradientSprite = Sprite.Create(gradientTexture,
            new Rect(0, 0, gradientTexture.width, gradientTexture.height), new Vector2(0.5f, 0.5f));
        return gradientSprite;
    }

    private static readonly string[] OriginalStreetJpegChunks =
    {
        "/9j/4AAQSkZJRgABAgAAAQABAAD/2wBDAAYEBQYFBAYGBQYHBwYIChAKCgkJChQODwwQFxQYGBcUFhYaHSUfGhsjHBYWICwgIyYnKSopGR8tMC0oMCUoKSj/",
        "2wBDAQcHBwoIChMKChMoGhYaKCgoKCgoKCgoKCgoKCgoKCgoKCgoKCgoKCgoKCgoKCgoKCgoKCgoKCgoKCgoKCgoKCj/wAARCAJYAyADASIAAhEBAxEB/8QA",
        "HwAAAQUBAQEBAQEAAAAAAAAAAAECAwQFBgcICQoL/8QAtRAAAgEDAwIEAwUFBAQAAAF9AQIDAAQRBRIhMUEGE1FhByJxFDKBkaEII0KxwRVS0fAkM2JyggkK",
        "FhcYGRolJicoKSo0NTY3ODk6Q0RFRkdISUpTVFVWV1hZWmNkZWZnaGlqc3R1dnd4eXqDhIWGh4iJipKTlJWWl5iZmqKjpKWmp6ipqrKztLW2t7i5usLDxMXG",
        "x8jJytLT1NXW19jZ2uHi4+Tl5ufo6erx8vP09fb3+Pn6/8QAHwEAAwEBAQEBAQEBAQAAAAAAAAECAwQFBgcICQoL/8QAtREAAgECBAQDBAcFBAQAAQJ3AAEC",
        "AxEEBSExBhJBUQdhcRMiMoEIFEKRobHBCSMzUvAVYnLRChYkNOEl8RcYGRomJygpKjU2Nzg5OkNERUZHSElKU1RVVldYWVpjZGVmZ2hpanN0dXZ3eHl6goOE",
        "hYaHiImKkpOUlZaXmJmaoqOkpaanqKmqsrO0tba3uLm6wsPExcbHyMnK0tPU1dbX2Nna4uPk5ebn6Onq8vP09fb3+Pn6/9oADAMBAAIRAxEAPwDwYKM8EjPb",
        "IwPwpgchtr8ZHB6frUruBnJwTwKaqhjk4JPPIz+X61yHpkluR5Q98kevWlljJHyfKx5z0FRhT0DMp6g7sipMuh+b517kD+lA+gyAtG2xxwOjAcVOuCCQQ2PQ",
        "0wOrDaCpz2JxkUoRR93IOO3FAIcFUtnblv71QBniLbuVJyCO1CtKvVTIOg7fpT5SvlNuxnGRngigB6kFcrg9uKZMpwNrMDnHB6UkMaiMY4PU80hRxglt3IPI",
        "xSsHQdkqwUg4xy1PBDMpByCDjH4UhYMQDk5GcMODS4A5TGcdjTYxHQ87TtPUY7UkUjJ8smcddwB4z6mkVmON6/L3P/1qnQqwxgnqOVOP88UAKUR2ypzjH3SP",
        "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",
    };

    // Original plucked harmonics: no recorded samples, copyrighted songs, or imported files.
    AudioClip MakePluck(string clipName, float[] frequencies, float seconds)
    {
        const int rate = 44100;
        int length = Mathf.CeilToInt(seconds * rate);
        float[] data = new float[length];
        float delay = frequencies.Length == 1 ? 0f : 0.038f;
        for (int i = 0; i < length; i++)
        {
            float t = (float)i / rate;
            float value = 0f;
            for (int j = 0; j < frequencies.Length; j++)
            {
                float age = t - j * delay;
                if (age < 0f) continue;
                float envelope = Mathf.Min(1f, age * 600f) * Mathf.Exp(-age * 32f);
                float p = 2f * Mathf.PI * frequencies[j] * age;
                float harmonics = Mathf.Sin(p) + 0.33f * Mathf.Sin(p * 2f) +
                    0.17f * Mathf.Sin(p * 3f) + 0.07f * Mathf.Sin(p * 4f);
                value += envelope * harmonics * 0.28f;
            }
            data[i] = Mathf.Clamp(value, -1f, 1f) * Mathf.Clamp01((seconds - t) * 110f);
        }
        AudioClip clip = AudioClip.Create(clipName, length, 1, rate, false);
        clip.SetData(data, 0);
        return clip;
    }

    void PlaySound(AudioClip clip)
    {
        if (menuAudio != null && clip != null) menuAudio.PlayOneShot(clip, menuSoundVolume);
    }

    void SuspendWorld()
    {
        suspended.Clear();
        hiddenCanvases.Clear();
        foreach (Canvas c in FindObjectsByType<Canvas>(FindObjectsSortMode.None))
        {
            if (c == overlay || c.gameObject.scene != levelScene || !c.enabled) continue;
            hiddenCanvases.Add(c);
            c.enabled = false;
        }
        foreach (MonoBehaviour b in FindObjectsByType<MonoBehaviour>(FindObjectsSortMode.None))
        {
            if (b == null || !b.isActiveAndEnabled || b == this) continue;
            string n = b.GetType().Name;
            bool control = n == "PupcatController" || n == "PupcatAttack" || n == "PupcatParry";
            bool enemy = b is Enemy || b.GetComponentInParent<Enemy>() != null;
            bool hazard = n == "BouncingTires" || n == "SpeedingBike" || n == "FallingFlowerpot" ||
                          n == "SlickLeaves" || n == "HauntingGhostHazard";
            bool other = n == "BellTimer" || n == "BossArena" || n == "LevelGoal" || b is EventSystem;
            // WetConcrete is intentionally not disabled: its OnDisable may release a trapped player.
            if ((b.gameObject.scene == levelScene && (control || enemy || hazard || other)) || n == "DevTools")
            {
                suspended.Add(b);
                b.enabled = false;
            }
        }
    }

    void RestoreWorld(bool leaving)
    {
        foreach (MonoBehaviour b in suspended)
            if (b != null && (!leaving || b.gameObject.scene != levelScene)) b.enabled = true;
        suspended.Clear();
        if (!leaving)
            foreach (Canvas c in hiddenCanvases)
                if (c != null) c.enabled = true;
        hiddenCanvases.Clear();
    }

    void ReturnToGame()
    {
        if (overlay != null) overlay.gameObject.SetActive(false);
        RestoreWorld(false);
        phase = Phase.Running;
        Time.timeScale = 1f;
    }

    void OnDestroy()
    {
        if (Instance == this)
        {
            if (IsPaused)
            {
                RestoreWorld(phase == Phase.Leaving);
                Time.timeScale = 1f;
            }
            Instance = null;
        }
        if (overlay != null) Destroy(overlay.gameObject);
        if (selectClip != null) Destroy(selectClip);
        if (confirmClip != null) Destroy(confirmClip);
        if (gradientSprite != null) Destroy(gradientSprite);
        if (gradientTexture != null) Destroy(gradientTexture);
        foreach (Texture2D tex in pixelTextures)
            if (tex != null) Destroy(tex);
        pixelTextures.Clear();
    }
}
