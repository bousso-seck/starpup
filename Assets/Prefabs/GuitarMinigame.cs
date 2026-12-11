using System.Collections.Generic;
using System.Globalization;
using UnityEngine;
using UnityEngine.InputSystem;

// Starpup: original two-height rhythm battle.
// Instantiated as an overlay inside the active gameplay scene.
[RequireComponent(typeof(AudioSource))]
public class GuitarMinigame : MonoBehaviour
{
    [Header("Music and timing")]
    public AudioClip guitarSong;
    [Min(1f)] public float bpm = 120f;
    public float songOffset = 0f;
    [Min(0.1f)] public float beatsPerNote = 1f;
    [Min(2f)] public float duration = 30f;
    [Tooltip("Optional text chart: one line per note, seconds followed by H or L; e.g. 1.25,H")]
    public TextAsset beatChart;
    [Range(0f, 1f)] public float musicVolume = 0.7f;

    [Header("Gameplay")]
    [Min(0.1f)] public float travelSeconds = 1.8f;
    [Min(0.01f)] public float perfectWindow = 0.075f;
    [Min(0.02f)] public float goodWindow = 0.18f;
    [Range(0f, 1f)] public float cleanThreshold = 0.70f;

    private Transform player;
    public void SetPlayer(Transform target) { player = target; }

    // Fixed logical coordinates; OnGUI scales to the current screen.
    const float W = 1280f, H = 720f;
    const float SpawnX = 1190f;
    float HitX = 360f;
    readonly float[] LaneY = { 285f, 465f };
    static readonly Color[] LaneColor = {
        new Color(1f, 0.37f, 0.60f),
        new Color(0.30f, 0.83f, 0.95f)
    };
    static readonly int[] Pattern = { 0, 1, 0, 0, 1, 1, 0, 1, 1, 0, 1, 0 };

    class Note
    {
        public float time;
        public int lane;
        public bool resolved;
    }

    readonly List<Note> notes = new List<Note>();
    readonly float[] flashUntil = new float[2];
    readonly float[] feedbackUntil = new float[2];
    readonly string[] feedback = { "", "" };
    AudioSource source;
    Texture2D circle;
    SpriteRenderer playerSprite;
    Vector2 playerScreen = new Vector2(285f, 370f);
    double startDSP;
    float songLength;
    float resultsAt;
    int hits, misses, wrongPresses, perfects, combo, bestCombo, score;
    bool finished, leaving;
    GUIStyle title, normal, small, bold, huge, button, feedbackStyle;
    static readonly Color Panel = new Color(0.035f, 0.055f, 0.10f, 0.88f);

    float SongTime => (float)(AudioSettings.dspTime - startDSP);
    float Accuracy => notes.Count > 0
        ? Mathf.Clamp01((float)hits / (notes.Count + wrongPresses))
        : 0f;
    bool Clean => hits > 0 && Accuracy >= cleanThreshold;

    void Start()
    {
        source = GetComponent<AudioSource>();
        source.Stop();
        source.playOnAwake = false;
        source.loop = false;
        source.spatialBlend = 0f;
        source.pitch = 1f;
        source.ignoreListenerPause = true;
        source.volume = musicVolume;
        if (guitarSong != null) source.clip = guitarSong;
        else guitarSong = source.clip;

        travelSeconds = Mathf.Max(0.1f, travelSeconds);
        goodWindow = Mathf.Max(0.02f, goodWindow);
        perfectWindow = Mathf.Clamp(perfectWindow, 0.01f, goodWindow);
        songLength = guitarSong != null ? guitarSong.length : Mathf.Max(2f, duration);

        BuildChart();
        circle = BuildCircle();
        if (player != null) playerSprite = player.GetComponentInChildren<SpriteRenderer>();

        // A short pre-roll lets notes approach before the first beat.
        startDSP = AudioSettings.dspTime + Mathf.Max(3f, travelSeconds + 0.25f);
        if (guitarSong != null) source.PlayScheduled(startDSP);
        else Debug.LogWarning("GuitarMinigame: assign a song to Guitar Song or the AudioSource.");
    }

    void BuildChart()
    {
        notes.Clear();
        if (beatChart != null)
        {
            foreach (string line in beatChart.text.Split('\n'))
            {
                string row = line.Trim();
                if (row.Length == 0 || row.StartsWith("#")) continue;
                string[] parts = row.Split(',');
                if (parts.Length != 2) continue;
                float t;
                if (!float.TryParse(parts[0].Trim(), NumberStyles.Float,
                    CultureInfo.InvariantCulture, out t)) continue;
                string lane = parts[1].Trim().ToUpperInvariant();
                if (float.IsNaN(t) || float.IsInfinity(t) ||
                    t < 0f || t > songLength - goodWindow ||
                    (lane != "H" && lane != "L")) continue;
                notes.Add(new Note { time = t, lane = lane == "H" ? 0 : 1 });
            }
            notes.Sort((a, b) => a.time.CompareTo(b.time));
            if (notes.Count > 0) return;
            Debug.LogWarning("No valid chart notes; using BPM grid.");
        }
        float interval = Mathf.Max(0.1f, 60f / Mathf.Max(1f, bpm) * beatsPerNote);
        float first = songOffset;
        if (float.IsNaN(first) || float.IsInfinity(first)) first = 0f;
        if (first < 0f) first += Mathf.Ceil(-first / interval) * interval;
        for (int i = 0; first + i * interval <= songLength - goodWindow && i < 50000; i++)
        {
            notes.Add(new Note { time = first + i * interval, lane = Pattern[i % Pattern.Length] });
        }
    }

    void Update()
    {
        if (leaving) return;
        Keyboard kb = Keyboard.current;
        Gamepad pad = Gamepad.current;
        bool high = (kb != null && kb.qKey.wasPressedThisFrame) ||
                    (pad != null && pad.leftTrigger.wasPressedThisFrame);
        bool low = (kb != null && kb.eKey.wasPressedThisFrame) ||
                   (pad != null && pad.rightTrigger.wasPressedThisFrame);

        if (kb != null && kb.escapeKey.wasPressedThisFrame)
        {
            Leave(false);
            return;
        }

        if (finished)
        {
            if (Time.unscaledTime >= resultsAt + 0.8f && (high || low))
                Leave(true);
            return;
        }

        float now = SongTime;
        foreach (Note n in notes)
        {
            if (!n.resolved && now > n.time + goodWindow)
            {
                n.resolved = true;
                misses++;
                combo = 0;
                Show(n.lane, "MISS");
            }
        }
        if (high) Strike(0, now);
        if (low) Strike(1, now);
        if (now >= songLength + goodWindow)
        {
            finished = true;
            resultsAt = Time.unscaledTime;
            source.Stop();
        }
    }

    void Strike(int lane, float now)
    {
        flashUntil[lane] = Time.unscaledTime + 0.24f;
        // Ignore presses during the count-in, but allow the first note's early window.
        if (now < -goodWindow) return;
        Note best = null;
        float error = goodWindow;
        foreach (Note n in notes)
        {
            if (n.resolved || n.lane != lane) continue;
            float diff = Mathf.Abs(n.time - now);
            if (diff <= error) { best = n; error = diff; }
        }
        if (best == null)
        {
            wrongPresses++;
            combo = 0;
            Show(lane, "MISS");
            return;
        }
        best.resolved = true;
        hits++;
        combo++;
        bestCombo = Mathf.Max(bestCombo, combo);
        if (error <= perfectWindow)
        {
            perfects++;
            score += 100 + Mathf.Min(combo, 20) * 5;
            Show(lane, "PERFECT");
        }
        else
        {
            score += 60 + Mathf.Min(combo, 20) * 5;
            Show(lane, "GOOD");
        }
    }

    void Show(int lane, string message)
    {
        feedback[lane] = message;
        feedbackUntil[lane] = Time.unscaledTime + 0.55f;
    }

    void Leave(bool completed)
    {
        if (leaving) return;
        leaving = true;
        source.Stop();
        GuitarCombatTrigger.FinishCombat(completed, completed && Clean);
    }

    Texture2D BuildCircle()
    {
        var tex = new Texture2D(64, 64, TextureFormat.RGBA32, false);
        tex.hideFlags = HideFlags.DontSave;
        Color[] pixels = new Color[64 * 64];
        for (int y = 0; y < 64; y++)
            for (int x = 0; x < 64; x++)
            {
                float d = Vector2.Distance(new Vector2(x, y), new Vector2(31.5f, 31.5f));
                pixels[y * 64 + x] = new Color(1, 1, 1, Mathf.Clamp01(31.5f - d));
            }
        tex.SetPixels(pixels);
        tex.Apply();
        return tex;
    }

    void OnDestroy()
    {
        if (circle != null) Destroy(circle);
    }

    // Initialize GUI.skin-dependent objects only inside OnGUI.
    void MakeStyles()
    {
        if (title != null) return;
        title = Style(26, FontStyle.Bold, TextAnchor.MiddleLeft);
        title.wordWrap = false;
        title.clipping = TextClipping.Clip;
        normal = Style(24, FontStyle.Normal, TextAnchor.MiddleCenter);
        small = Style(18, FontStyle.Normal, TextAnchor.MiddleCenter);
        bold = Style(25, FontStyle.Bold, TextAnchor.MiddleCenter);
        huge = Style(48, FontStyle.Bold, TextAnchor.MiddleCenter);
        feedbackStyle = Style(22, FontStyle.Bold, TextAnchor.MiddleCenter);
        button = new GUIStyle(GUI.skin.button) { fontSize = 23, fontStyle = FontStyle.Bold };
    }

    GUIStyle Style(int size, FontStyle weight, TextAnchor anchor)
    {
        var s = new GUIStyle(GUI.skin.label) { fontSize = size, fontStyle = weight, alignment = anchor };
        s.normal.textColor = Color.white;
        return s;
    }

    void Fill(Rect r, Color c, Texture tex = null)
    {
        Color old = GUI.color;
        GUI.color = c;
        GUI.DrawTexture(r, tex != null ? tex : Texture2D.whiteTexture);
        GUI.color = old;
    }

    void Dot(float x, float y, float radius, Color c)
    {
        Fill(new Rect(x - radius, y - radius, radius * 2, radius * 2), c, circle);
    }

    void PositionLanes(float scale)
    {
        Camera cam = Camera.main;
        if (player != null && cam != null)
        {
            Vector3 world = playerSprite != null ? playerSprite.bounds.center : player.position;
            Vector3 screen = cam.WorldToScreenPoint(world);
            if (screen.z > 0f)
            {
                playerScreen = new Vector2(
                    (screen.x - (Screen.width - W * scale) / 2f) / scale,
                    (Screen.height - screen.y - (Screen.height - H * scale) / 2f) / scale);
            }
        }
        // Keep the hit line by Starpup, while reserving room on the right for incoming notes.
        HitX = Mathf.Clamp(playerScreen.x + 78f, 140f, 850f);
        float center = Mathf.Clamp(playerScreen.y, 215f, 480f);
        LaneY[0] = center - 55f;
        LaneY[1] = center + 55f;
    }

    void DrawFeedback(int lane, float y)
    {
        float left = feedbackUntil[lane] - Time.unscaledTime;
        if (left <= 0f) return;
        string message = feedback[lane];
        float age = 1f - Mathf.Clamp01(left / 0.55f);
        float alpha = Mathf.Clamp01(left / 0.18f);
        Color c = message == "PERFECT" ? new Color(1f, 0.88f, 0.36f) :
                  message == "GOOD" ? new Color(0.45f, 1f, 0.77f) :
                  new Color(1f, 0.38f, 0.37f);
        Rect badge = new Rect(HitX - 65f, y - 58f - age * 17f, 130f, 28f);
        Fill(badge, new Color(Panel.r, Panel.g, Panel.b, 0.9f * alpha));
        Fill(new Rect(badge.x, badge.yMax - 2f, badge.width, 2f),
            new Color(c.r, c.g, c.b, alpha));
        Color previous = GUI.color;
        GUI.color = new Color(c.r, c.g, c.b, alpha);
        GUI.Label(badge, message, feedbackStyle);
        GUI.color = previous;
    }

    void OnGUI()
    {
        if (source == null || circle == null) return;
        MakeStyles();
        int originalDepth = GUI.depth;
        GUI.depth = -100;
        Matrix4x4 original = GUI.matrix;
        float scale = Mathf.Min(Screen.width / W, Screen.height / H);
        GUI.matrix = Matrix4x4.TRS(
            new Vector3((Screen.width - W * scale) / 2f, (Screen.height - H * scale) / 2f, 0),
            Quaternion.identity, new Vector3(scale, scale, 1));
        float now = SongTime;

        PositionLanes(scale);
        // A faint tint only. The actual world remains the backdrop.
        Fill(new Rect(0, 0, W, H), new Color(0.035f, 0.04f, 0.08f, 0.08f));

        // Slim HUD across the top, rather than a large opaque overlay.
        Fill(new Rect(24, 52, 1232, 66), Panel);
        Fill(new Rect(24, 52, 5, 66), LaneColor[0]);
        GUI.Label(new Rect(43, 56, 440, 40), "GUITAR DUEL", title);
        GUI.Label(new Rect(827, 56, 410, 40),
            "SCORE " + score.ToString("000000") + "    COMBO " + combo + "x", bold);
        Fill(new Rect(43, 102, 1194, 4), new Color(0.28f, 0.30f, 0.42f));
        Fill(new Rect(43, 102, 1194 * Mathf.Clamp01(now / songLength), 4), LaneColor[1]);

        // Narrow guide rails and luminous strike rings.
        for (int lane = 0; lane < 2; lane++)
        {
            float y = LaneY[lane];
            Color c = LaneColor[lane];
            float flash = Mathf.Clamp01((flashUntil[lane] - Time.unscaledTime) / 0.24f);
            Fill(new Rect(HitX - 10, y - 28, SpawnX - HitX + 42, 56),
                new Color(c.r, c.g, c.b, 0.06f + flash * 0.12f));
            Fill(new Rect(HitX, y - 1, SpawnX - HitX + 34, 2),
                new Color(c.r, c.g, c.b, 0.50f));
            if (flash > 0f)
                Dot(HitX, y, 46f - flash * 9f, new Color(c.r, c.g, c.b, flash * 0.36f));
            Dot(HitX, y, 31f + flash * 3f, c);
            Dot(HitX, y, 25f, Panel);
            if (flash > 0f) Dot(HitX, y, 20f * flash, Color.white);
            GUI.Label(new Rect(HitX - 64f, y - 19f, 30f, 38f),
                lane == 0 ? "Q" : "E", bold);
        }
        Fill(new Rect(HitX - 1, LaneY[0] - 32, 2, LaneY[1] - LaneY[0] + 64),
            new Color(1f, 1f, 1f, 0.35f));

        if (!finished)
        {
            foreach (Note n in notes)
            {
                if (n.resolved) continue;
                float remaining = n.time - now;
                if (remaining > travelSeconds || remaining < -goodWindow) continue;
                float x = HitX + (SpawnX - HitX) * remaining / travelSeconds;
                float y = LaneY[n.lane];
                Color c = LaneColor[n.lane];
                Fill(new Rect(x + 10f, y - 3f, 26f, 6f), new Color(c.r, c.g, c.b, 0.45f));
                Dot(x, y, 24f, new Color(c.r, c.g, c.b, 0.22f));
                Dot(x, y, 19f, c);
                Dot(x, y, 10f, new Color(0.07f, 0.09f, 0.15f));
                Dot(x - 3f, y - 3f, 3f, Color.white);
            }
            for (int lane = 0; lane < 2; lane++)
                DrawFeedback(lane, LaneY[lane]);
        }

        // Small, always-visible keyboard and gamepad control badges.
        for (int lane = 0; lane < 2; lane++)
        {
            float x = 379f + lane * 268f;
            Color c = LaneColor[lane];
            bool flashing = Time.unscaledTime < flashUntil[lane];
            Fill(new Rect(x, 616, 254, 66), Panel);
            Fill(new Rect(x, 616, 4, 66), c);
            Fill(new Rect(x + 12, 627, 43, 43), flashing ? c : new Color(c.r, c.g, c.b, 0.25f));
            GUI.Label(new Rect(x + 12, 627, 43, 43), lane == 0 ? "Q" : "E", bold);
            GUI.Label(new Rect(x + 61, 619, 185, 32), lane == 0 ? "HIGH  /  L2 (LT)" : "LOW  /  R2 (RT)", small);
            GUI.Label(new Rect(x + 61, 647, 185, 28), lane == 0 ? "LEFT TRIGGER" : "RIGHT TRIGGER", small);
        }
        GUI.Label(new Rect(24, 665, 190, 34), "ESC: Cancel", small);

        // Countdown uses the same DSP clock as the audio and note motion.
        if (!finished && now < 0.35f)
        {
            string count = now < 0f ? Mathf.CeilToInt(-now).ToString() : "GO!";
            Fill(new Rect(552, 52, 176, 48), Panel);
            GUI.Label(new Rect(552, 91, 176, 64), count, huge);
        }

        if (finished)
        {
            Fill(new Rect(0, 0, W, H), new Color(0.02f, 0.03f, 0.08f, 0.45f));
            Fill(new Rect(270, 175, 740, 370), new Color(0.12f, 0.15f, 0.24f));
            GUI.Label(new Rect(290, 200, 700, 66), Clean ? "CLEAN RUN" : "SLOPPY RUN", huge);
            GUI.Label(new Rect(300, 275, 680, 44),
                "Accuracy: " + Mathf.RoundToInt(Accuracy * 100f) + "%  |  Score: " + score, bold);
            GUI.Label(new Rect(300, 320, 680, 40),
                "Perfect: " + perfects + "  |  Hits: " + hits + "  |  Misses: " + (misses + wrongPresses) + "  |  Best combo: " + bestCombo, small);
            GUI.Label(new Rect(300, 375, 680, 45),
                Clean ? "Clean performance qualifies for a healing reward." : "Song completed. No healing reward.", normal);
            if (Time.unscaledTime >= resultsAt + 0.8f &&
                GUI.Button(new Rect(470, 445, 340, 57), "Return  /  Q, E, L2, R2", button))
                Leave(true);
        }
        GUI.matrix = original;
        GUI.depth = originalDepth;
    }
}