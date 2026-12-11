using UnityEngine;

// The Quiet One: a possessed classmate with unpredictable delayed attacks.
// Add this to a duplicate of a normal Possessed enemy. Keeps the shared Enemy
// brain, health, dodge, parry, grudge and guitar systems intact.
[DefaultExecutionOrder(-100)]
[DisallowMultipleComponent]
[RequireComponent(typeof(Enemy))]
public class QuietOneEnemy : MonoBehaviour
{
    [Header("Unpredictable attack timing")]
    [Min(0.05f)] public float shortestWindup = 0.28f;
    [Min(0.05f)] public float longestWindup = 1.15f;
    [Min(0.05f)] public float shortestFollowUp = 0.20f;
    [Min(0.05f)] public float longestFollowUp = 0.85f;
    [Min(0f)] public float moveSpeed = 3.4f;
    [Tooltip("Hide the usual yellow attack-zone warning. The enemy still gives a subtle body-color cue.")]
    public bool hideAttackWarning = true;

    [Header("Appearance")]
    [Tooltip("Draw a unique hooded classmate automatically; turn off to keep your own sprite.")]
    public bool useBuiltInArt = true;
    public Sprite customSprite;

    Enemy enemy;
    EnemyData originalData;
    EnemyData runtimeData;
    SpriteRenderer body;
    Sprite originalSprite;
    SpriteRenderer warning;
    Sprite generatedSprite;
    Texture2D generatedTexture;
    Enemy.State lastState;
    bool stateKnown;

    void Awake()
    {
        enemy = GetComponent<Enemy>();
        body = GetComponent<SpriteRenderer>();

        if (enemy.data == null)
        {
            Debug.LogWarning("Quiet One needs the original Possessed enemy's Enemy Data assigned.", this);
            enabled = false;
            return;
        }

        // Clone only this enemy's settings in memory, never change a shared data asset.
        originalData = enemy.data;
        runtimeData = Instantiate(originalData);
        runtimeData.hideFlags = HideFlags.DontSave;
        runtimeData.name = "Quiet One Runtime Data";
        runtimeData.characterName = "The Quiet One";
        runtimeData.isPossessed = true;
        runtimeData.moveSpeed = moveSpeed;
        runtimeData.recoverChase = 0.2f;
        runtimeData.recoverTime = 0.45f;
        runtimeData.swingsPerAttack = 2;
        runtimeData.comboGap = 0.18f;
        runtimeData.attackDamage = 2f;
        runtimeData.canBeParried = true;
        enemy.data = runtimeData;
        RollFirstSwing();
        RollFollowUp();

        if (body != null)
        {
            originalSprite = body.sprite;
            if (customSprite != null)
            {
                body.sprite = customSprite;
                runtimeData.bodyColor = Color.white;
            }
            else if (useBuiltInArt)
            {
                body.sprite = BuildHoodedSprite();
                runtimeData.bodyColor = Color.white;
            }
            else
            {
                runtimeData.bodyColor = new Color(0.26f, 0.58f, 0.67f, 1f);
            }
        }
    }

    void Update()
    {
        if (runtimeData == null || !enemy.enabled || enemy.brainPaused || Time.timeScale <= 0f)
            return;

        // Run before Enemy.Update. Each fresh approach or follow-up gets its own
        // random windup; the existing Enemy brain still performs the actual swing.
        Enemy.State current = enemy.CurrentState;
        if (!stateKnown || current != lastState)
        {
            if (current == Enemy.State.Approach) RollFirstSwing();
            if (current == Enemy.State.Recover) RollFollowUp();
            lastState = current;
            stateKnown = true;
        }
    }

    void LateUpdate()
    {
        if (!hideAttackWarning || runtimeData == null || !enemy.enabled ||
            enemy.brainPaused || Time.timeScale <= 0f ||
            enemy.CurrentState != Enemy.State.Telegraph)
            return;

        // Suppress the bright yellow tutorial box only during the windup.
        // Enemy still shows its normal red attack flash when the actual hit lands.
        if (warning == null)
        {
            Transform zone = transform.Find("SwingZone");
            if (zone != null) warning = zone.GetComponent<SpriteRenderer>();
        }
        if (warning != null) warning.enabled = false;
        if (body != null)
        {
            Color tint = runtimeData.bodyColor;
            body.color = new Color(tint.r * 0.85f, tint.g * 0.82f, tint.b, tint.a);
        }
    }

    void RollFirstSwing()
    {
        float min = Mathf.Max(0.05f, shortestWindup);
        runtimeData.telegraphTime = Random.Range(min, Mathf.Max(min, longestWindup));
    }

    void RollFollowUp()
    {
        float min = Mathf.Max(0.05f, shortestFollowUp);
        runtimeData.comboTelegraphTime = Random.Range(min, Mathf.Max(min, longestFollowUp));
    }

    Sprite BuildHoodedSprite()
    {
        // Original self-contained hooded character art, sized to match a one-unit placeholder.
        const int size = 96;
        generatedTexture = new Texture2D(size, size, TextureFormat.RGBA32, false);
        generatedTexture.filterMode = FilterMode.Point;
        generatedTexture.wrapMode = TextureWrapMode.Clamp;
        generatedTexture.hideFlags = HideFlags.DontSave;
        Color[] pixels = new Color[size * size];
        Color outline = new Color(0.09f, 0.12f, 0.21f);
        Color hood = new Color(0.24f, 0.45f, 0.58f);
        Color hoodLight = new Color(0.38f, 0.66f, 0.73f);
        Color jacket = new Color(0.26f, 0.31f, 0.45f);
        Color face = new Color(0.13f, 0.17f, 0.29f);
        Color eyes = new Color(0.96f, 0.82f, 0.40f);
        Color shoes = new Color(0.13f, 0.17f, 0.25f);

        for (int y = 0; y < size; y++)
        for (int x = 0; x < size; x++)
        {
            float u = (x + 0.5f) / size;
            float v = (y + 0.5f) / size;
            float dx = u - 0.5f;
            Color c = Color.clear;

            // Short legs and shoes.
            bool leg = v > 0.025f && v < 0.26f
                && ((u > 0.28f && u < 0.45f) || (u > 0.55f && u < 0.72f));
            if (leg) c = v < 0.105f ? shoes : outline;

            // Oversized school jacket, with sloping shoulders.
            float jacketWidth = Mathf.Lerp(0.29f, 0.23f, Mathf.InverseLerp(0.20f, 0.59f, v));
            if (v >= 0.19f && v <= 0.59f && Mathf.Abs(dx) <= jacketWidth)
            {
                c = Mathf.Abs(dx) > jacketWidth - 0.025f || v < 0.22f
                    ? outline : jacket;
                if (Mathf.Abs(dx) < 0.018f) c = outline;
                if (v > 0.32f && v < 0.41f && Mathf.Abs(dx) > 0.10f && Mathf.Abs(dx) < 0.20f)
                    c = hood;
            }

            // Hood and its shadowed opening.
            float outside = Mathf.Pow(dx / 0.35f, 2f) + Mathf.Pow((v - 0.70f) / 0.28f, 2f);
            if (outside <= 1f)
            {
                c = outside > 0.84f ? outline :
                    Color.Lerp(hood, hoodLight, Mathf.Clamp01((v - 0.50f) * 1.7f));
                float opening = Mathf.Pow(dx / 0.24f, 2f) + Mathf.Pow((v - 0.65f) / 0.18f, 2f);
                if (opening <= 1f) c = opening > 0.84f ? outline : face;
                if (v >= 0.65f && v <= 0.69f &&
                    ((u > 0.37f && u < 0.44f) || (u > 0.56f && u < 0.63f)))
                    c = eyes;
            }

            pixels[y * size + x] = c;
        }

        generatedTexture.SetPixels(pixels);
        generatedTexture.Apply();
        generatedSprite = Sprite.Create(generatedTexture, new Rect(0, 0, size, size),
            new Vector2(0.5f, 0.5f), size);
        generatedSprite.hideFlags = HideFlags.DontSave;
        return generatedSprite;
    }

    void OnDestroy()
    {
        if (enemy != null && enemy.data == runtimeData) enemy.data = originalData;
        if (body != null && body.sprite == generatedSprite) body.sprite = originalSprite;
        if (runtimeData != null) Destroy(runtimeData);
        if (generatedSprite != null) Destroy(generatedSprite);
        if (generatedTexture != null) Destroy(generatedTexture);
    }
}
