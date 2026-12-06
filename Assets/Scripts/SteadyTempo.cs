using UnityEngine;

// Power-up: briefly slows the level while keeping the pupcat at normal speed.
// Add this to a pickup object with a SpriteRenderer; its trigger is created automatically.
public class SteadyTempo : MonoBehaviour
{
    public float slowScale = 0.4f;
    public float duration = 5f;
    public float pickupRadius = 0.8f;
    public float size = 1.2f;
    public float bobHeight = 0.2f;
    public float bobSpeed = 2.5f;

    private bool taken;
    private Vector3 startPos;
    private Vector3 baseScale;
    private static Sprite tempoSprite;

    void Awake()
    {
        CircleCollider2D circle = GetComponent<CircleCollider2D>();
        if (circle == null) circle = gameObject.AddComponent<CircleCollider2D>();
        circle.isTrigger = true;
        circle.radius = pickupRadius;

        SpriteRenderer sprite = GetComponent<SpriteRenderer>();
        if (sprite == null) sprite = gameObject.AddComponent<SpriteRenderer>();
        if (sprite.sprite == null)
        {
            sprite.sprite = GetTempoSprite();
            transform.localScale = new Vector3(size, size, 1f);
        }
        sprite.sortingOrder = 5;

        startPos = transform.position;
        baseScale = transform.localScale;
    }

    void Update()
    {
        float t = Time.time * bobSpeed;
        transform.position = startPos + Vector3.up * (Mathf.Sin(t) * bobHeight);
        transform.localScale = baseScale * (1f + Mathf.Sin(t * 2f) * 0.04f);
    }

    void OnTriggerEnter2D(Collider2D other)
    {
        if (taken || other.GetComponentInParent<PupcatController>() == null) return;

        taken = true;
        GameFeel.TempoTapper(slowScale, duration);
        GameFeel.Play(GameFeel.Sound.Parry);
        Destroy(gameObject);
    }

    void OnDrawGizmosSelected()
    {
        Gizmos.color = new Color(0.55f, 0.8f, 1f, 0.7f);
        Gizmos.DrawWireSphere(transform.position, pickupRadius);
    }

    static Sprite GetTempoSprite()
    {
        if (tempoSprite != null) return tempoSprite;

        const int resolution = 96;
        const float faceY = -0.06f;
        Texture2D texture = new Texture2D(resolution, resolution, TextureFormat.RGBA32, false);
        texture.filterMode = FilterMode.Bilinear;

        Color clear = new Color(0f, 0f, 0f, 0f);
        Color glow = new Color(0.2f, 0.9f, 1f, 0.24f);
        Color outline = new Color(0.04f, 0.12f, 0.25f, 1f);
        Color face = new Color(0.08f, 0.3f, 0.52f, 1f);
        Color faceLight = new Color(0.1f, 0.55f, 0.72f, 1f);
        Color cyan = new Color(0.45f, 0.96f, 1f, 1f);
        Color white = new Color(0.9f, 1f, 1f, 1f);

        for (int y = 0; y < resolution; y++)
        {
            for (int x = 0; x < resolution; x++)
            {
                float u = (x - (resolution - 1) / 2f) / (resolution / 2f);
                float v = (y - (resolution - 1) / 2f) / (resolution / 2f);
                float dx = u;
                float dy = v - faceY;
                float radius = Mathf.Sqrt(dx * dx + dy * dy);
                Color color = clear;

                if (radius < 0.9f) color = glow;
                if (radius < 0.79f) color = outline;
                if (radius < 0.69f) color = face;
                if (radius < 0.55f && dy > 0.05f) color = faceLight;

                if (radius < 0.62f && radius > 0.56f) color = cyan;
                for (int tick = 0; tick < 12; tick++)
                {
                    float angle = tick * Mathf.PI / 6f;
                    float inner = tick % 3 == 0 ? 0.43f : 0.48f;
                    Vector2 from = new Vector2(Mathf.Sin(angle) * inner, faceY + Mathf.Cos(angle) * inner);
                    Vector2 to = new Vector2(Mathf.Sin(angle) * 0.53f, faceY + Mathf.Cos(angle) * 0.53f);
                    if (DistanceToSegment(new Vector2(u, v), from, to) < 0.018f)
                        color = tick % 3 == 0 ? white : cyan;
                }

                Vector2 center = new Vector2(0f, faceY);
                Vector2 handTip = new Vector2(0.23f, 0.37f);
                if (DistanceToSegment(new Vector2(u, v), center, handTip) < 0.035f) color = white;
                if ((new Vector2(u, v) - handTip).sqrMagnitude < 0.075f * 0.075f) color = cyan;
                if ((new Vector2(u, v) - center).sqrMagnitude < 0.07f * 0.07f) color = white;

                if (u > -0.12f && u < 0.12f && v > 0.68f && v < 0.82f) color = outline;
                if (u > -0.22f && u < -0.08f && v > 0.76f && v < 0.88f) color = cyan;
                if (u > 0.08f && u < 0.22f && v > 0.76f && v < 0.88f) color = cyan;

                for (int side = -1; side <= 1; side += 2)
                {
                    float arcRadius = Mathf.Sqrt((u - side * 0.78f) * (u - side * 0.78f) +
                                                 (v - 0.1f) * (v - 0.1f));
                    if (arcRadius > 0.22f && arcRadius < 0.26f && side * u > 0.72f && v > -0.05f)
                        color = cyan;
                }

                texture.SetPixel(x, y, color);
            }
        }

        texture.Apply();
        tempoSprite = Sprite.Create(texture, new Rect(0f, 0f, resolution, resolution),
            new Vector2(0.5f, 0.5f), resolution);
        return tempoSprite;
    }

    static float DistanceToSegment(Vector2 point, Vector2 start, Vector2 end)
    {
        Vector2 segment = end - start;
        float t = Mathf.Clamp01(Vector2.Dot(point - start, segment) / segment.sqrMagnitude);
        return Vector2.Distance(point, start + segment * t);
    }
}
