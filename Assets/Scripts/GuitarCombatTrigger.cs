
    
  
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.EventSystems;

[RequireComponent(typeof(Enemy))]
public class GuitarCombatTrigger : MonoBehaviour
{
    public Transform player;
    public float interactionDistance = 3f;
    [Tooltip("Drag the RhythmGameManager prefab here; do not use the old scene.")]
    public GuitarMinigame minigamePrefab;

    private Enemy enemy;
    private bool freed;
    private bool playtestPreview;
    private GuitarMinigame overlay;
    private static GuitarCombatTrigger active;
    private float previousTimeScale;
    private readonly List<MonoBehaviour> suspended = new List<MonoBehaviour>();
    private readonly List<AudioSource> pausedAudio = new List<AudioSource>();

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetSession() { active = null; }

    void Awake()
    {
        enemy = GetComponent<Enemy>();
    }

    void Update()
    {
            if (Debug.isDebugBuild &&
        active == null &&
        Time.timeScale > 0f &&
        minigamePrefab != null &&
        Keyboard.current != null &&
        Keyboard.current.mKey.wasPressedThisFrame)
    {
        PupcatController p = FindFirstObjectByType<PupcatController>();

        if (p != null)
        {
            player = p.transform;
            playtestPreview = true;
            Begin();
            return;
        }
    }
        if (active == this)
        {
            if (overlay == null) End(false, false);
            else Time.timeScale = 0f;
            return;
        }

        if (active != null || freed || !enemy || !enemy.enabled ||
            enemy.CurrentState == Enemy.State.Defeated ||
            enemy.CurrentState == Enemy.State.Exhausted || Time.timeScale <= 0f)
            return;

        Keyboard kb = Keyboard.current;
        Gamepad pad = Gamepad.current;
        bool guitarPressed = (kb != null && kb.gKey.wasPressedThisFrame) ||
                             (pad != null && pad.rightShoulder.wasPressedThisFrame);
        if (!guitarPressed) return;

        if (player == null)
        {
            PupcatController p = FindFirstObjectByType<PupcatController>();
            if (p != null) player = p.transform;
        }
        if (player == null ||
            Vector2.Distance(transform.position, player.position) > interactionDistance)
            return;

        if (enemy.data == null || !enemy.data.isPossessed)
        {
            Debug.Log("Guitar fizzles! Not possessed.");
            return;
        }

        if (minigamePrefab == null)
        {
            Debug.LogWarning("Assign the RhythmGameManager prefab on " + name, this);
            return;
        }

        // If several possessed classmates are in range, only the closest starts.
        float distance = Vector2.Distance(transform.position, player.position);
        foreach (GuitarCombatTrigger t in FindObjectsByType<GuitarCombatTrigger>(FindObjectsSortMode.None))
        {
            if (t == this || t.freed || !t.isActiveAndEnabled || t.minigamePrefab == null ||
                t.enemy == null || !t.enemy.enabled || t.enemy.data == null ||
                !t.enemy.data.isPossessed || t.enemy.CurrentState == Enemy.State.Defeated ||
                t.enemy.CurrentState == Enemy.State.Exhausted) continue;
            float other = Vector2.Distance(t.transform.position, player.position);
            if (other <= t.interactionDistance && other < distance) return;
        }

        Begin();
    }

    void Begin()
    {
        active = this;
        previousTimeScale = Time.timeScale;
        Time.timeScale = 0f;

        // Stop gameplay input, enemy scripts, and known hazard updates.
        // Physics and scaled-time movement/timers also freeze automatically.
        foreach (MonoBehaviour b in FindObjectsByType<MonoBehaviour>(FindObjectsSortMode.None))
        {
            if (b == null || !b.enabled || b is GuitarCombatTrigger) continue;
            string type = b.GetType().Name;
            bool playerControl = type == "PupcatController" ||
                                 type == "PupcatAttack" || type == "PupcatParry";
            bool enemyControl = b is Enemy ||
                (b.GetComponentInParent<Enemy>() != null);
            bool hazardControl = type == "BouncingTires" || type == "SpeedingBike" ||
                                 type == "FallingFlowerpot" || type == "SlickLeaves";
            bool otherControl = b is EventSystem || type == "BossArena" ||
                                type == "BellTimer" || type == "LevelGoal";
            // WetConcrete stays enabled: its OnDisable can release the trapped player.
            if (playerControl || enemyControl || hazardControl || otherControl)
            {
                suspended.Add(b);
                b.enabled = false;
            }
        }

        // Preserve the current level music position.
        foreach (AudioSource audio in FindObjectsByType<AudioSource>(FindObjectsSortMode.None))
        {
            if (audio != null && audio.isPlaying)
            {
                audio.Pause();
                pausedAudio.Add(audio);
            }
        }

        overlay = Instantiate(minigamePrefab);
        overlay.name = "Active Guitar Duel";
        overlay.SetPlayer(player);
    }

    public static void FinishCombat(bool success, bool clean)
    {
        if (active != null)
            active.End(success, clean);
        else
            Debug.Log("Guitar duel preview: no active encounter.");
    }

    void End(bool completed, bool clean)
    {
        if (active != this) return;
        if (overlay != null)
        {
            AudioSource audio = overlay.GetComponent<AudioSource>();
            if (audio != null) audio.Stop();
            Destroy(overlay.gameObject);
        }
        overlay = null;

        RestoreWorld();

        bool wasPreview = playtestPreview;
        playtestPreview = false;

        if (completed && !wasPreview)
        {
            freed = true;
            // Keep the classmate in the scene but prevent any further attacks.
            foreach (MonoBehaviour b in GetComponentsInChildren<MonoBehaviour>(true))
            {
                if (b != this && (b is Enemy || b.GetComponentInParent<Enemy>() == enemy))
                    b.enabled = false;
            }
            if (enemy != null) enemy.brainPaused = true;
            Rigidbody2D rb = GetComponent<Rigidbody2D>();
            if (rb != null) rb.linearVelocity = Vector2.zero;
            SpriteRenderer sprite = GetComponent<SpriteRenderer>();
            if (sprite != null) sprite.color = new Color(0.5f, 1f, 0.7f);
            if (clean && player != null)
            {
                PupcatHealth health = player.GetComponent<PupcatHealth>();
                if (health == null) health = player.GetComponentInParent<PupcatHealth>();
                if (health != null) health.Heal(100);
            }
        }
    }

    void RestoreWorld()
    {
        foreach (MonoBehaviour b in suspended)
            if (b != null) b.enabled = true;
        suspended.Clear();
        foreach (AudioSource audio in pausedAudio)
            if (audio != null) audio.UnPause();
        pausedAudio.Clear();
        Time.timeScale = previousTimeScale;
        active = null;
    }

    void OnDestroy()
    {
        if (active != this) return;
        if (overlay != null) Destroy(overlay.gameObject);
        RestoreWorld();
    }
}


