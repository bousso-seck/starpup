using UnityEngine;

// Starpup: a later-route haunting hazard. Place this empty object at ground level.
// Uses the existing health system, without requiring changes to the player.
[DisallowMultipleComponent]
public class HauntingGhostHazard : MonoBehaviour
{
    [Header("Placement")]
    [Min(0.1f)] public float width = 1.25f;
    [Min(0.1f)] public float height = 1.15f;
    [Min(0.5f)] public float triggerRange = 5f;
    public Sprite ghostSprite; // Optional: blank uses built-in ghost artwork.

    [Header("Haunting cycle")]
    [Min(0.1f)] public float warningTime = 0.9f;
    [Min(0.1f)] public float activeTime = 1.5f;
    [Min(0.1f)] public float cooldownTime = 1.6f;
    [Min(1)] public int damage = 1; // One point = half a courage heart.

    [Header("Optional story requirement")]
    [Tooltip("Off for easy playtesting. On: only haunts when a prior level banked at least three grudge points.")]
    public bool requirePriorGrudge = false;

    enum Phase { Dormant, Warning, Active, Cooldown }
    Phase phase;
    float phaseTimer;
    bool hitThisAppearance;
    PupcatHealth health;
    Collider2D playerBody;
    SpriteRenderer visual;
    Sprite generatedSprite;
    Texture2D generatedTexture;

    void Start()
    {
        if (requirePriorGrudge && Grudge.Carried < Grudge.FullHauntPoints)
        {
            enabled = false;
            return;
        }

        GameObject art = new GameObject("Ghost Visual");
        art.transform.SetParent(transform, false);
        art.transform.localPosition = new Vector3(0f, height / 2f + 0.04f, 0f);
        visual = art.AddComponent<SpriteRenderer>();
        visual.sprite = ghostSprite != null ? ghostSprite : MakeGhostSprite();
        visual.sortingOrder = 10;

        Vector3 spriteSize = visual.sprite.bounds.size;
        art.transform.localScale = new Vector3(
            width / Mathf.Max(0.01f, spriteSize.x),
            height / Mathf.Max(0.01f, spriteSize.y), 1f);

        SetPhase(Phase.Dormant);
        FindPlayer();
    }

    void FindPlayer()
    {
        health = FindFirstObjectByType<PupcatHealth>();
        if (health != null) playerBody = health.GetComponent<Collider2D>();
    }

    void Update()
    {
        // Other gameplay, and this hazard, must freeze during guitar duels.
        if (Time.timeScale <= 0f || visual == null) return;
        if (health == null || playerBody == null)
        {
            FindPlayer();
            if (health == null || playerBody == null) return;
        }
        if (health.IsDefeated) return;

        float elapsed = Time.deltaTime;
        phaseTimer += elapsed;
        bool nearby = Mathf.Abs(health.transform.position.x - transform.position.x) <= triggerRange
            && Mathf.Abs(health.transform.position.y - transform.position.y) <= 4f;

        switch (phase)
        {
            case Phase.Dormant:
                visual.color = new Color(1f, 1f, 1f, 0.17f);
                if (nearby) SetPhase(Phase.Warning);
                break;

            case Phase.Warning:
                float pulse = 0.5f + 0.5f * Mathf.Sin(phaseTimer * 17f);
                visual.color = new Color(1f, 0.65f, 0.95f, 0.3f + 0.55f * pulse);
                if (phaseTimer >= warningTime) SetPhase(Phase.Active);
                break;

            case Phase.Active:
                visual.color = Color.white;
                if (!hitThisAppearance && PlayerOverlaps())
                {
                    // One damage event per apparition, not one per frame.
                    hitThisAppearance = true;
                    float push = playerBody.bounds.center.x < transform.position.x ? -1f : 1f;
                    health.TakeDamage(Mathf.Max(1, damage), push);
                }
                if (phaseTimer >= activeTime) SetPhase(Phase.Cooldown);
                break;

            case Phase.Cooldown:
                visual.color = new Color(1f, 1f, 1f, 0.12f);
                if (phaseTimer >= cooldownTime) SetPhase(Phase.Dormant);
                break;
        }
    }

    void SetPhase(Phase next)
    {
        phase = next;
        phaseTimer = 0f;
        if (next == Phase.Active)
        {
            hitThisAppearance = false;
            if (visual != null) visual.color = Color.white;
        }
        else if (visual != null)
        {
            visual.color = new Color(1f, 1f, 1f, next == Phase.Warning ? 0.5f : 0.17f);
        }
    }

    bool PlayerOverlaps()
    {
        Bounds p = playerBody.bounds;
        Vector3 center = transform.TransformPoint(new Vector3(0f, height / 2f, 0f));
        Vector3 scale = transform.lossyScale;
        float halfW = width * Mathf.Abs(scale.x) * 0.5f;
        float halfH = height * Mathf.Abs(scale.y) * 0.5f;
        return p.max.x > center.x - halfW && p.min.x < center.x + halfW
            && p.max.y > center.y - halfH && p.min.y < center.y + halfH;
    }

    Sprite MakeGhostSprite()
    {
        const int n = 96;
        generatedTexture = new Texture2D(n, n, TextureFormat.RGBA32, false);
        generatedTexture.filterMode = FilterMode.Bilinear;
        generatedTexture.wrapMode = TextureWrapMode.Clamp;
        generatedTexture.hideFlags = HideFlags.DontSave;
        var pixels = new Color[n * n];

        Color outline = new Color(0.20f, 0.09f, 0.38f, 1f);
        Color lavender = new Color(0.77f, 0.55f, 1f, 1f);
        Color pale = new Color(0.93f, 0.84f, 1f, 1f);

        for (int y = 0; y < n; y++)
        for (int x = 0; x < n; x++)
        {
            float u = (x + 0.5f) / n;
            float v = (y + 0.5f) / n;
            Color color = Color.clear;
            float dx = u - 0.5f;
            float head = Mathf.Pow(dx / 0.40f, 2f) + Mathf.Pow((v - 0.60f) / 0.36f, 2f);
            float hem = 0.12f + 0.045f * Mathf.Cos(u * Mathf.PI * 7f);
            bool body = Mathf.Abs(dx) < 0.40f && v >= hem && v <= 0.61f;
            if (head <= 1f || body)
            {
                bool edge = (v > 0.61f && head > 0.84f)
                    || (v <= 0.61f && (Mathf.Abs(dx) > 0.37f || v < hem + 0.025f));
                color = edge ? outline : Color.Lerp(lavender, pale, Mathf.Clamp01((v - 0.10f) / 0.8f));
                bool eye = Mathf.Pow((u - 0.37f) / 0.045f, 2f)
                         + Mathf.Pow((v - 0.60f) / 0.074f, 2f) < 1f
                         || Mathf.Pow((u - 0.63f) / 0.045f, 2f)
                         + Mathf.Pow((v - 0.60f) / 0.074f, 2f) < 1f;
                bool mouth = Mathf.Pow((u - 0.50f) / 0.047f, 2f)
                           + Mathf.Pow((v - 0.42f) / 0.053f, 2f) < 1f;
                if (eye || mouth) color = outline;
            }
            pixels[y * n + x] = color;
        }
        generatedTexture.SetPixels(pixels);
        generatedTexture.Apply();
        generatedSprite = Sprite.Create(generatedTexture, new Rect(0, 0, n, n), new Vector2(0.5f, 0.5f), n);
        generatedSprite.hideFlags = HideFlags.DontSave;
        return generatedSprite;
    }

    void OnDestroy()
    {
        if (generatedSprite != null) Destroy(generatedSprite);
        if (generatedTexture != null) Destroy(generatedTexture);
    }

    void OnDrawGizmosSelected()
    {
        Matrix4x4 previous = Gizmos.matrix;
        Gizmos.matrix = transform.localToWorldMatrix;
        Gizmos.color = new Color(0.75f, 0.4f, 1f, 0.9f);
        Gizmos.DrawWireCube(new Vector3(0f, height / 2f, 0f), new Vector3(width, height, 0.05f));
        Gizmos.color = new Color(0.7f, 0.5f, 1f, 0.5f);
        Gizmos.DrawLine(new Vector3(-triggerRange, 0f, 0f), new Vector3(triggerRange, 0f, 0f));
        Gizmos.matrix = previous;
    }
}
