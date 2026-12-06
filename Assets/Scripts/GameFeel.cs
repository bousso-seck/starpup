using System.Collections;
using UnityEngine;

// "Game feel" helpers: hit-stop, camera shake, dust puffs and placeholder sounds.
// Nothing to attach: it creates itself when you press Play.
// Other scripts call:
//   GameFeel.HitStop(seconds)        a tiny freeze when something hits
//   GameFeel.Shake(strength, secs)   camera shake
//   GameFeel.Dust(position, count)   little dust puffs
//   GameFeel.SlowMo(scale, secs)     slow motion (0.5 = half speed), e.g. for a close dodge
//   GameFeel.Play(GameFeel.Sound.X)  a sound. By default a beep or thump made from code.
//
// TO USE REAL SOUNDS: make the folder Assets/Resources/Sfx and drop in audio files named exactly like
// the sounds: Swing, Hit, Parry, Guard, Hurt, Jump, Land, Roll, Defeat, Heavy, Finisher, Dash, Flashbang, Ringing
// (for example Assets/Resources/Sfx/Hit.wav). Roll = the ground roll, Dash = the air dash. A file with a matching name replaces the placeholder.
// For several versions of one sound, number them: Roll1.wav, Roll2.wav, Roll3.wav (up to 9).
// One of them is picked at random each time, so repeated sounds don't get boring.
// Needs an Audio Listener in the scene (the Main Camera has one by default).
public class GameFeel : MonoBehaviour
{
    static GameFeel instance;

    public static float CurrentTimeScale { get { return Time.timeScale; } }

    // The camera adds this to its position every frame (see CameraFollow).
    public static Vector3 ShakeOffset { get; private set; }

    public enum Sound { Swing, Hit, Parry, Guard, Hurt, Jump, Land, Roll, Defeat, Heavy, Dash, BikeBell, BikeRide, HeavyCharge, HeavyHit, HeavyMiss,
                        Combo1Miss, Combo1Hit, Combo2Miss, Combo2Hit, FinisherMiss, FinisherHit,
                        CrouchMiss, CrouchHit, AirMiss, AirHit, DashStrikeMiss, DashStrikeHit,
                        PotWarning, PotSmash,
                        EnemyWindup, EnemySwing, EnemyDefeat, EnemyThrow,
                        BossWhistle, BossRush, BossSurge, GateSlam, GateRise,
                        Flashbang, Ringing, TempoTick }

    private const float MasterVolume = 0.7f; // turn all the placeholder sounds up or down here

    private float shakeStrength;
    private float shakeDuration = 0.01f;
    private float shakeEnd;
    private float freezeEnd;
    private bool frozen;
    private float slowScale = 1f;
    private float slowEnd;
    private bool slowActive;
    private float tempoEffectEnd;
    private float nextTempoTick;

    private AudioSource audioSource;
    private AudioSource heldSource;   // plays a sound that can be stopped early
    private Coroutine heldFade;
    private AudioClip[] clips;
    private AudioClip[][] variants; // every sound can have several versions; one is picked at random
    private Sprite dustSprite;
    private Texture2D tempoVignette;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Create()
    {
        if (instance != null) return;
        GameObject go = new GameObject("GameFeel");
        instance = go.AddComponent<GameFeel>();
        DontDestroyOnLoad(go);
    }

    void Awake()
    {
        audioSource = gameObject.AddComponent<AudioSource>();
        audioSource.playOnAwake = false;

        // A second speaker for a sound that can be cut off again (the heavy strike's loading sound).
        heldSource = gameObject.AddComponent<AudioSource>();
        heldSource.playOnAwake = false;

        // MakeClip(length, start pitch, end pitch, how noisy 0-1, how fast it fades, volume)
        clips = new AudioClip[System.Enum.GetValues(typeof(Sound)).Length];
        clips[(int)Sound.Swing]  = MakeClip(0.10f, 300f, 120f, 0.9f, 25f, 0.35f);  // whoosh
        clips[(int)Sound.Hit]    = MakeClip(0.15f, 160f, 60f, 0.5f, 20f, 0.7f);    // thump
        clips[(int)Sound.Parry]  = MakeClip(0.25f, 900f, 1400f, 0.05f, 12f, 0.45f); // bright ping
        clips[(int)Sound.Guard]  = MakeClip(0.06f, 600f, 700f, 0f, 40f, 0.2f);      // tiny tick
        clips[(int)Sound.Hurt]   = MakeClip(0.25f, 220f, 90f, 0.3f, 10f, 0.7f);    // ouch
        clips[(int)Sound.Jump]   = MakeClip(0.12f, 250f, 500f, 0.05f, 14f, 0.3f);   // hop
        clips[(int)Sound.Land]   = MakeClip(0.10f, 90f, 50f, 0.4f, 28f, 0.45f);     // soft thud
        clips[(int)Sound.Roll]   = MakeClip(0.20f, 200f, 200f, 0.95f, 9f, 0.3f);    // scuff
        clips[(int)Sound.Defeat] = MakeClip(0.40f, 200f, 40f, 0.4f, 6f, 0.7f);     // sinking
        clips[(int)Sound.Heavy]    = MakeClip(0.22f, 220f, 70f, 0.7f, 12f, 0.5f);   // big whoosh
        // Every attack has one sound for hitting air (Miss) and one for hitting an enemy (Hit).
        clips[(int)Sound.Combo1Miss]   = MakeClip(0.10f, 320f, 130f, 0.9f, 25f, 0.35f);   // light whoosh
        clips[(int)Sound.Combo1Hit]    = MakeClip(0.15f, 170f, 65f, 0.5f, 20f, 0.6f);     // thump
        clips[(int)Sound.Combo2Miss]   = MakeClip(0.10f, 280f, 110f, 0.9f, 25f, 0.38f);   // a slightly lower whoosh
        clips[(int)Sound.Combo2Hit]    = MakeClip(0.15f, 150f, 55f, 0.5f, 20f, 0.65f);    // a slightly deeper thump
        clips[(int)Sound.FinisherMiss] = MakeClip(0.28f, 400f, 90f, 0.6f, 10f, 0.55f);    // sharp swoosh
        clips[(int)Sound.FinisherHit]  = MakeClip(0.30f, 180f, 45f, 0.55f, 9f, 0.8f);     // big crack
        clips[(int)Sound.CrouchMiss]   = MakeClip(0.09f, 400f, 200f, 0.9f, 28f, 0.3f);    // quick low swish
        clips[(int)Sound.CrouchHit]    = MakeClip(0.12f, 220f, 90f, 0.5f, 24f, 0.5f);
        clips[(int)Sound.AirMiss]      = MakeClip(0.12f, 500f, 250f, 0.8f, 20f, 0.3f);    // airy whoosh
        clips[(int)Sound.AirHit]       = MakeClip(0.14f, 200f, 80f, 0.45f, 20f, 0.55f);
        clips[(int)Sound.DashStrikeMiss] = MakeClip(0.16f, 700f, 220f, 0.9f, 14f, 0.35f); // fast whoosh
        clips[(int)Sound.DashStrikeHit]  = MakeClip(0.20f, 190f, 50f, 0.5f, 14f, 0.7f);

        // The falling flowerpot.
        clips[(int)Sound.PotWarning] = MakeClip(0.12f, 800f, 650f, 0.1f, 20f, 0.25f);  // a short "tink" as it starts to wobble
        clips[(int)Sound.PotSmash]   = MakeClip(0.30f, 500f, 120f, 0.95f, 9f, 0.6f);   // a crunchy crash

        // Enemies.
        clips[(int)Sound.EnemyWindup] = MakeClip(0.18f, 400f, 600f, 0.3f, 12f, 0.25f); // a short rising "hup" as they wind up
        clips[(int)Sound.EnemySwing]  = MakeClip(0.12f, 260f, 100f, 0.9f, 22f, 0.4f);  // the swing itself
        clips[(int)Sound.EnemyThrow]  = MakeClip(0.15f, 500f, 220f, 0.5f, 18f, 0.35f); // a thrown projectile leaving the hand
        clips[(int)Sound.EnemyDefeat] = MakeClip(0.35f, 300f, 80f, 0.4f, 7f, 0.6f);    // going down

        // The gym teacher boss and the arena gate.
        clips[(int)Sound.BossWhistle] = MakeClip(0.45f, 2400f, 2900f, 0.05f, 3f, 0.3f); // a shrill whistle
        clips[(int)Sound.BossRush]    = MakeClip(0.50f, 150f, 400f, 0.8f, 5f, 0.4f);    // a rising charge
        clips[(int)Sound.BossSurge]   = MakeClip(0.60f, 90f, 200f, 0.5f, 3.5f, 0.6f);   // a deep roar as the grudge boils over
        clips[(int)Sound.GateSlam]    = MakeClip(0.60f, 120f, 35f, 0.9f, 4f, 0.9f);     // the iron gate crashing down
        clips[(int)Sound.GateRise]    = MakeClip(0.70f, 80f, 140f, 0.7f, 2.5f, 0.35f);  // the gate grinding open

        clips[(int)Sound.Dash]     = MakeClip(0.16f, 700f, 250f, 0.85f, 14f, 0.3f);  // airy whoosh
        clips[(int)Sound.HeavyCharge] = MakeClip(0.6f, 100f, 500f, 0.3f, 2f, 0.3f);  // a rising hum while it loads
        clips[(int)Sound.HeavyHit]    = MakeClip(0.3f, 140f, 40f, 0.6f, 9f, 0.8f);     // a big thump
        clips[(int)Sound.HeavyMiss]   = MakeClip(0.25f, 250f, 80f, 0.9f, 10f, 0.4f);   // a heavy empty whoosh
        clips[(int)Sound.BikeBell] = MakeClip(0.35f, 1500f, 1500f, 0f, 7f, 0.35f);   // a bike bell ring
        clips[(int)Sound.BikeRide] = MakeClip(0.55f, 150f, 350f, 0.7f, 4f, 0.3f);    // a rising whoosh as it zips past
        clips[(int)Sound.Flashbang] = MakeClip(0.55f, 2600f, 280f, 0.98f, 3.5f, 0.95f); // a harsher, longer blast
        clips[(int)Sound.Ringing] = MakeClip(2.2f, 1700f, 1650f, 0.02f, 0.25f, 0.16f); // a sustained high-pitched ring
        clips[(int)Sound.TempoTick] = MakeClip(0.055f, 2300f, 1100f, 0.18f, 65f, 0.32f);

        // Real sound files in Assets/Resources/Sfx replace the placeholders above.
        // "Roll" is one file; "Roll1", "Roll2", ... are several versions to pick from at random.
        variants = new AudioClip[clips.Length][];
        foreach (Sound s in System.Enum.GetValues(typeof(Sound)))
        {
            var found = new System.Collections.Generic.List<AudioClip>();
            AudioClip single = Resources.Load<AudioClip>("Sfx/" + s);
            if (single != null) found.Add(single);
            for (int n = 1; n <= 9; n++)
            {
                AudioClip numbered = Resources.Load<AudioClip>("Sfx/" + s + n);
                if (numbered != null) found.Add(numbered);
            }
            variants[(int)s] = (found.Count > 0) ? found.ToArray() : new AudioClip[] { clips[(int)s] };
        }

        // A 1x1 white pixel, centered, used for the dust puffs.
        Texture2D tex = new Texture2D(1, 1);
        tex.SetPixel(0, 0, Color.white);
        tex.Apply();
        dustSprite = Sprite.Create(tex, new Rect(0f, 0f, 1f, 1f), new Vector2(0.5f, 0.5f), 1f);
        tempoVignette = MakeTempoVignette();
    }

    // Builds a short sound from a sine wave (the pitch slides from start to end) mixed with noise.
    AudioClip MakeClip(float seconds, float freqStart, float freqEnd, float noise, float decay, float volume)
    {
        const int rate = 44100;
        int count = Mathf.CeilToInt(seconds * rate);
        float[] data = new float[count];
        float phase = 0f;

        for (int i = 0; i < count; i++)
        {
            float t = (float)i / count;      // 0 to 1 through the sound
            float time = (float)i / rate;    // seconds
            float freq = Mathf.Lerp(freqStart, freqEnd, t);
            phase += 2f * Mathf.PI * freq / rate;

            float tone = Mathf.Sin(phase);
            float hiss = Random.value * 2f - 1f;
            float fade = Mathf.Exp(-decay * time);
            data[i] = (tone * (1f - noise) + hiss * noise) * fade * volume;
        }

        AudioClip clip = AudioClip.Create("fx", count, 1, rate, false);
        clip.SetData(data, 0);
        return clip;
    }

    // Plays one of the placeholder sounds.
    public static void Play(Sound sound)
    {
        if (instance == null || instance.audioSource == null) return;
        AudioClip[] options = instance.variants[(int)sound];
        instance.audioSource.PlayOneShot(options[Random.Range(0, options.Length)], MasterVolume);
    }

    // Starts a sound that can be cut off again with StopHeld (the heavy strike's loading sound).
    public static void PlayHeld(Sound sound)
    {
        if (instance == null || instance.heldSource == null) return;
        if (instance.heldFade != null)
        {
            instance.StopCoroutine(instance.heldFade);
            instance.heldFade = null;
        }
        AudioClip[] options = instance.variants[(int)sound];
        instance.heldSource.volume = MasterVolume;
        instance.heldSource.clip = options[Random.Range(0, options.Length)];
        instance.heldSource.Play();
    }

    // Cuts the held sound off straight away (a 0.04 second fade so it doesn't click).
    public static void StopHeld()
    {
        if (instance == null || instance.heldSource == null || !instance.heldSource.isPlaying) return;
        if (instance.heldFade != null) instance.StopCoroutine(instance.heldFade);
        instance.heldFade = instance.StartCoroutine(instance.FadeHeld());
    }

    IEnumerator FadeHeld()
    {
        float start = instance.heldSource.volume;
        float t = 0f;
        while (t < 0.04f)
        {
            t += Time.unscaledDeltaTime;
            heldSource.volume = Mathf.Max(0f, start * (1f - t / 0.04f));
            yield return null;
        }
        heldSource.Stop();
        heldSource.volume = MasterVolume;
        heldFade = null;
    }

    // Freezes the whole game for a split second, so a hit feels heavy.
    public static void HitStop(float seconds)
    {
        if (instance == null) return;
        instance.StartFreeze(seconds);
    }

    // Slows the game down for a moment. scale 0.5 = half speed. Time here is real seconds.
    public static void SlowMo(float scale, float seconds)
    {
        if (instance == null) return;
        instance.slowScale = Mathf.Clamp(scale, 0.05f, 1f);
        instance.slowEnd = Time.unscaledTime + seconds;
        instance.slowActive = true;
        if (!instance.frozen) Time.timeScale = instance.slowScale;
    }

    // Slows the level and adds the tempo power-up's screen tint and ticking.
    public static void TempoTapper(float scale, float seconds)
    {
        if (instance == null) return;

        float end = Time.unscaledTime + seconds;
        instance.slowScale = Mathf.Clamp(scale, 0.05f, 1f);
        instance.slowEnd = Mathf.Max(instance.slowEnd, end);
        instance.slowActive = true;
        if (!instance.frozen) Time.timeScale = instance.slowScale;
        instance.tempoEffectEnd = Mathf.Max(instance.tempoEffectEnd, end);
        instance.nextTempoTick = Time.unscaledTime;
    }

    // Shakes the camera. strength is in world units (0.1 is a small bump), then it fades out.
    public static void Shake(float strength, float seconds)
    {
        if (instance == null) return;
        instance.shakeStrength = Mathf.Max(instance.shakeStrength * 0.5f, strength);
        instance.shakeDuration = Mathf.Max(seconds, 0.01f);
        instance.shakeEnd = Time.unscaledTime + seconds;
    }

    // Kicks up a few small dust puffs at a position (usually the pupcat's feet).
    // direction pushes them sideways: 1 = right, -1 = left, 0 = just up.
    public static void Dust(Vector3 position, int count, float direction)
    {
        if (instance == null) return;
        for (int i = 0; i < count; i++)
        {
            instance.StartCoroutine(instance.PuffRoutine(position, direction));
        }
    }

    IEnumerator PuffRoutine(Vector3 position, float direction)
    {
        GameObject go = new GameObject("Dust");
        go.transform.position = position + new Vector3(Random.Range(-0.3f, 0.3f), 0.05f, 0f);

        float size = Random.Range(0.12f, 0.24f);
        go.transform.localScale = new Vector3(size, size, 1f);

        SpriteRenderer sr = go.AddComponent<SpriteRenderer>();
        sr.sprite = dustSprite;
        sr.sortingOrder = 4;

        Color color = new Color(0.85f, 0.8f, 0.7f, 0.8f);
        Vector2 velocity = new Vector2(Random.Range(-1f, 1f) + direction * Random.Range(0.5f, 2f), Random.Range(0.4f, 1.4f));
        float life = Random.Range(0.25f, 0.45f);
        float age = 0f;

        while (age < life)
        {
            if (go == null) yield break; // the scene was restarted while this puff was alive
            age += Time.deltaTime;
            float k = age / life;
            go.transform.position += (Vector3)(velocity * Time.deltaTime);
            go.transform.localScale = new Vector3(size * (1f + k), size * (1f + k), 1f);
            color.a = 0.8f * (1f - k);
            sr.color = color;
            yield return null;
        }

        if (go != null) Destroy(go);
    }

    void StartFreeze(float seconds)
    {
        float end = Time.unscaledTime + seconds;
        if (frozen && end <= freezeEnd) return; // already frozen for longer
        freezeEnd = end;
        if (!frozen) StartCoroutine(FreezeRoutine());
    }

    IEnumerator FreezeRoutine()
    {
        frozen = true;
        Time.timeScale = 0f;
        while (Time.unscaledTime < freezeEnd) yield return null;
        Time.timeScale = (slowActive && Time.unscaledTime < slowEnd) ? slowScale : 1f;
        frozen = false;
    }

    void Update()
    {
        if (Time.unscaledTime < tempoEffectEnd)
        {
            if (Time.unscaledTime >= nextTempoTick)
            {
                Play(Sound.TempoTick);
                nextTempoTick = Time.unscaledTime + 0.8f;
            }
        }
        else
        {
            tempoEffectEnd = 0f;
        }

        // End the slow motion when its time is up. (Only touches the speed while a slow-mo is active.)
        if (slowActive && !frozen && Time.unscaledTime >= slowEnd)
        {
            slowActive = false;
            Time.timeScale = 1f;
        }

        float remaining = shakeEnd - Time.unscaledTime;
        if (remaining > 0f)
        {
            float fade = remaining / shakeDuration;
            Vector2 jitter = Random.insideUnitCircle * shakeStrength * fade;
            ShakeOffset = new Vector3(jitter.x, jitter.y, 0f);
        }
        else
        {
            ShakeOffset = Vector3.zero;
            shakeStrength = 0f;
        }
    }

    void OnGUI()
    {
        if (tempoVignette == null || Time.unscaledTime >= tempoEffectEnd) return;

        float fade = Mathf.Clamp01((tempoEffectEnd - Time.unscaledTime) / 0.4f);
        GUI.color = new Color(1f, 1f, 1f, fade);
        GUI.DrawTexture(new Rect(0f, 0f, Screen.width, Screen.height), tempoVignette);
        GUI.color = Color.white;
    }

    static Texture2D MakeTempoVignette()
    {
        const int resolution = 128;
        Texture2D texture = new Texture2D(resolution, resolution, TextureFormat.RGBA32, false);
        texture.filterMode = FilterMode.Bilinear;
        Color tint = new Color(0.5f, 0.8f, 1f, 1f);

        for (int y = 0; y < resolution; y++)
        {
            for (int x = 0; x < resolution; x++)
            {
                float u = (x / (float)(resolution - 1) - 0.5f) * 2f;
                float v = (y / (float)(resolution - 1) - 0.5f) * 2f;
                float radius = Mathf.Sqrt(u * u + v * v);
                float edge = Mathf.Clamp01((radius - 0.45f) / 0.7f);
                tint.a = edge * edge * (3f - 2f * edge) * 0.32f;
                texture.SetPixel(x, y, tint);
            }
        }

        texture.Apply();
        return texture;
    }
}