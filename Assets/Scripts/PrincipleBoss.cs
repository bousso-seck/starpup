using System.Collections.Generic;
using UnityEngine;

// Put this on the principal alongside an Enemy component. The Enemy supplies health,
// stamina, parrying and hit reactions; this script drives the principal's two attacks.
[RequireComponent(typeof(Enemy))]
public class PrincipleBoss : MonoBehaviour, IBossArenaBoss
{
    [Header("Attack timing")]
    public float firstAttackDelay = 2f;
    public float attackCooldown = 2.5f;
    public float idleStopDistance = 4f;

    [Header("Enrage")]
    [Range(0.1f, 1f)]
    public float enrageHealthThreshold = 0.5f;
    [Range(0.1f, 1f)]
    public float enragedCooldownMultiplier = 0.55f;
    public float steamPuffInterval = 0.18f;
    public float steamPuffLifetime = 0.7f;
    public float steamPuffSize = 0.45f;
    public float steamHeadOffset = 0.15f;

    [Header("Stomp and shockwaves")]
    public float stompTelegraphTime = 0.9f;
    public float stompJumpForce = 13f;
    public float stompHorizontalSpeed = 8f;
    public float stompMaxDistance = 7f;
    public int stompDamage = 2;
    public float shockwaveSpeed = 8f;
    public float shockwaveDistance = 8f;
    public float shockwaveWidth = 1.1f;
    public float shockwaveHeight = 0.55f;
    public int shockwaveDamage = 1;

    [Header("Tongue grab and melee")]
    public float tongueTelegraphTime = 0.65f;
    public float tongueRange = 8f;
    public float tongueExtendSpeed = 20f;
    public float tonguePullSpeed = 8f;
    public float tonguePullTime = 0.9f;
    public float meleeTelegraphTime = 0.45f;
    public float meleeRange = 2.2f;
    public float meleeHeight = 1.8f;
    public int meleeDamage = 2;

    private enum Phase
    {
        Idle,
        StompTelegraph,
        StompJump,
        StompRecover,
        TongueTelegraph,
        TongueExtend,
        TonguePull,
        MeleeTelegraph,
        MeleeRecover
    }

    private sealed class Shockwave
    {
        public GameObject gameObject;
        public float direction;
        public float travelled;
        public float groundY;
        public bool hitPlayer;
    }

    private sealed class SteamPuff
    {
        public GameObject gameObject;
        public Vector3 startPosition;
        public float startTime;
        public float lifetime;
        public float size;
        public float horizontalDrift;
    }

    private Enemy enemy;
    private Rigidbody2D rb;
    private SpriteRenderer sprite;
    private Collider2D body;
    private PupcatController player;
    private PupcatHealth playerHealth;
    private PupcatParry playerParry;
    private Collider2D playerBody;

    private Phase phase;
    private float phaseStart;
    private float phaseEnd;
    private float nextAttackTime;
    private float targetX;
    private float attackDirection = 1f;
    private float tongueTargetLength;
    private bool fightStarted;
    private bool dormant;
    private bool enraged;
    private bool nextAttackIsStomp = true;
    private float throwPoseEnd;
    private float nextSteamPuff;
    private Transform warning;
    private SpriteRenderer tongue;
    private readonly List<Shockwave> shockwaves = new List<Shockwave>();
    private readonly List<SteamPuff> steamPuffs = new List<SteamPuff>();

    private static Sprite pixelSprite;
    private static Sprite centerPixelSprite;
    private static Sprite discSprite;

    void Awake()
    {
        enemy = GetComponent<Enemy>();
        rb = GetComponent<Rigidbody2D>();
        sprite = GetComponent<SpriteRenderer>();
        body = GetComponent<Collider2D>();

        if (enemy.data == null)
        {
            Debug.LogError("PrincipleBoss: the Enemy has no Data assigned.", this);
            enabled = false;
            return;
        }

        if (rb == null || sprite == null || body == null)
        {
            Debug.LogError("PrincipleBoss needs a Rigidbody2D, SpriteRenderer and Collider2D.", this);
            enabled = false;
            return;
        }

        warning = MakeWarning();
        tongue = MakeTongue();

        if (FindFirstObjectByType<BossArena>() != null)
        {
            dormant = true;
            enemy.brainPaused = true;
        }
    }

    void OnEnable()
    {
        if (enemy != null) enemy.Hit += OnEnemyHit;
    }

    void OnDisable()
    {
        if (enemy != null)
        {
            enemy.Hit -= OnEnemyHit;
            enemy.brainPaused = false;
        }
        HideAttackVisuals();
        ClearShockwaves();
        ClearSteamPuffs();
    }

    void Start()
    {
        player = FindFirstObjectByType<PupcatController>();
        if (player == null)
        {
            Debug.LogError("PrincipleBoss: no PupcatController found in the scene.", this);
            enabled = false;
            return;
        }

        playerBody = player.GetComponent<Collider2D>();
        playerHealth = player.GetComponent<PupcatHealth>();
        playerParry = player.GetComponent<PupcatParry>();
        if (playerBody == null || playerHealth == null)
        {
            Debug.LogError("PrincipleBoss: the Pupcat needs a Collider2D and PupcatHealth.", this);
            enabled = false;
        }
    }

    void Update()
    {
        if (player == null) return;

        UpdateShockwaves();

        if (enemy.CurrentState == Enemy.State.Defeated || enemy.CurrentState == Enemy.State.Exhausted)
        {
            EndEverything();
            return;
        }

        UpdateEnrage();

        if (dormant)
        {
            bool posing = Time.time < throwPoseEnd;
            sprite.color = posing
                ? (Mathf.FloorToInt(Time.time * 10f) % 2 == 0 ? new Color(1f, 0.6f, 0.2f) : Color.white)
                : enemy.data.bodyColor;
            return;
        }

        if (!fightStarted)
        {
            if (!enemy.IsAwake) return;
            BeginFight();
        }

        switch (phase)
        {
            case Phase.Idle:
                UpdateIdle();
                break;
            case Phase.StompTelegraph:
                if (Time.time >= phaseEnd) StartStompJump();
                break;
            case Phase.StompJump:
                break;
            case Phase.StompRecover:
                if (Time.time >= phaseEnd) FinishAttack();
                break;
            case Phase.TongueTelegraph:
                if (Time.time >= phaseEnd) StartTongueExtension();
                break;
            case Phase.TongueExtend:
                UpdateTongueExtension();
                break;
            case Phase.TonguePull:
                UpdateTonguePull();
                break;
            case Phase.MeleeTelegraph:
                if (Time.time >= phaseEnd) DoMelee();
                break;
            case Phase.MeleeRecover:
                if (Time.time >= phaseEnd) FinishAttack();
                break;
        }
    }

    public bool IsOver
    {
        get
        {
            return enemy == null || enemy.CurrentState == Enemy.State.Defeated
                   || enemy.CurrentState == Enemy.State.Exhausted || !gameObject.activeInHierarchy;
        }
    }

    public float HealthFraction { get { return enemy != null ? enemy.HealthFraction : 0f; } }
    public string BossName { get { return enemy != null && enemy.data != null ? enemy.data.characterName : gameObject.name; } }

    public void PlayThrowPose(float duration)
    {
        throwPoseEnd = Time.time + duration;
    }

    public void BeginFight()
    {
        if (fightStarted) return;
        dormant = false;
        fightStarted = true;
        enemy.Wake();
        enemy.brainPaused = true;
        nextAttackTime = Time.time + GetAttackDelay(firstAttackDelay);
        sprite.color = enemy.data.bodyColor;
    }

    void UpdateIdle()
    {
        float dx = player.transform.position.x - transform.position.x;
        float distance = Mathf.Abs(dx);
        float direction = dx >= 0f ? 1f : -1f;

        if (distance > idleStopDistance)
        {
            rb.linearVelocity = new Vector2(direction * enemy.data.moveSpeed, rb.linearVelocity.y);
            return;
        }

        rb.linearVelocity = new Vector2(0f, rb.linearVelocity.y);
        if (Time.time < nextAttackTime) return;

        if (nextAttackIsStomp) StartStompTelegraph();
        else StartTongueTelegraph();
        nextAttackIsStomp = !nextAttackIsStomp;
    }

    void StartStompTelegraph()
    {
        phase = Phase.StompTelegraph;
        phaseStart = Time.time;
        phaseEnd = Time.time + Mathf.Max(0.05f, stompTelegraphTime);
        attackDirection = player.transform.position.x >= transform.position.x ? 1f : -1f;
        targetX = Mathf.Clamp(player.transform.position.x,
            transform.position.x - stompMaxDistance, transform.position.x + stompMaxDistance);
        SetWarning(targetX, body.bounds.min.y + 0.06f, new Vector2(1.8f, 0.14f),
            new Color(1f, 0.2f, 0.12f, 0.75f));
        sprite.color = new Color(1f, 0.8f, 0.25f);
        GameFeel.Play(GameFeel.Sound.EnemyWindup);
    }

    void StartStompJump()
    {
        phase = Phase.StompJump;
        HideWarning();
        sprite.color = enemy.data.bodyColor;

        float gravity = Mathf.Abs(Physics2D.gravity.y * rb.gravityScale);
        float flightTime = gravity > 0.01f ? (2f * stompJumpForce / gravity) : 1f;
        flightTime = Mathf.Max(0.2f, flightTime);
        float horizontalVelocity = Mathf.Clamp((targetX - transform.position.x) / flightTime,
            -stompHorizontalSpeed, stompHorizontalSpeed);
        rb.linearVelocity = new Vector2(horizontalVelocity, stompJumpForce);
        GameFeel.Play(GameFeel.Sound.Jump);
    }

    void OnCollisionEnter2D(Collision2D collision)
    {
        TryLand(collision);
    }

    void OnCollisionStay2D(Collision2D collision)
    {
        TryLand(collision);
    }

    void TryLand(Collision2D collision)
    {
        if (phase != Phase.StompJump || rb.linearVelocity.y > 0.1f) return;

        for (int i = 0; i < collision.contactCount; i++)
        {
            if (collision.GetContact(i).normal.y > 0.5f)
            {
                LandStomp();
                return;
            }
        }
    }

    void LandStomp()
    {
        phase = Phase.StompRecover;
        phaseEnd = Time.time + 0.65f;
        rb.linearVelocity = new Vector2(0f, rb.linearVelocity.y);
        sprite.color = enemy.data.bodyColor;

        bool hit = PlayerInBounds(body.bounds) && !player.IsInvincible;
        if (hit && playerParry != null && playerParry.IsParrying)
        {
            bool exhausted = enemy.TakeParry(attackDirection);
            if (exhausted || enemy.CurrentState == Enemy.State.Defeated)
            {
                EndEverything();
                return;
            }
        }
        else if (hit)
        {
            playerHealth.TakeDamage(stompDamage, PushDirectionFromBoss());
        }
        else
        {
            bool exhausted = enemy.TakeWhiff(attackDirection);
            if (exhausted)
            {
                EndEverything();
                return;
            }
        }

        float groundY = body.bounds.min.y;
        SpawnShockwave(-1f, groundY);
        SpawnShockwave(1f, groundY);
        GameFeel.Play(GameFeel.Sound.HeavyHit);
        GameFeel.Shake(0.25f, 0.3f);
        GameFeel.Dust(new Vector3(transform.position.x, groundY, 0f), 10, 0f);
    }

    void SpawnShockwave(float direction, float groundY)
    {
        GameObject go = new GameObject("PrincipleShockwave");
        go.transform.position = new Vector3(transform.position.x, groundY + shockwaveHeight / 2f, 0f);
        go.transform.localScale = new Vector3(shockwaveWidth, shockwaveHeight, 1f);
        SpriteRenderer sr = go.AddComponent<SpriteRenderer>();
        sr.sprite = GetDiscSprite();
        sr.color = new Color(1f, 0.25f, 0.1f, 0.9f);
        sr.sortingOrder = sprite.sortingOrder + 1;

        shockwaves.Add(new Shockwave
        {
            gameObject = go,
            direction = direction,
            groundY = groundY
        });
    }

    void UpdateShockwaves()
    {
        for (int i = shockwaves.Count - 1; i >= 0; i--)
        {
            Shockwave wave = shockwaves[i];
            if (wave.gameObject == null)
            {
                shockwaves.RemoveAt(i);
                continue;
            }

            float distance = shockwaveSpeed * Time.deltaTime;
            wave.travelled += distance;
            wave.gameObject.transform.position += new Vector3(wave.direction * distance, 0f, 0f);

            Bounds playerBounds = playerBody.bounds;
            Vector3 center = wave.gameObject.transform.position;
            bool overlaps = playerBounds.max.x > center.x - shockwaveWidth / 2f
                            && playerBounds.min.x < center.x + shockwaveWidth / 2f
                            && playerBounds.max.y > wave.groundY
                            && playerBounds.min.y < wave.groundY + shockwaveHeight;
            if (!wave.hitPlayer && overlaps)
            {
                wave.hitPlayer = true;
                if (!player.IsInvincible)
                    playerHealth.TakeDamage(shockwaveDamage, wave.direction);
            }

            if (wave.travelled >= shockwaveDistance)
            {
                Destroy(wave.gameObject);
                shockwaves.RemoveAt(i);
            }
        }
    }

    void StartTongueTelegraph()
    {
        phase = Phase.TongueTelegraph;
        phaseEnd = Time.time + Mathf.Max(0.05f, tongueTelegraphTime);
        attackDirection = player.transform.position.x >= transform.position.x ? 1f : -1f;
        float playerEdge = playerBody.bounds.extents.x;
        tongueTargetLength = Mathf.Min(tongueRange,
            Mathf.Max(0.25f, Mathf.Abs(player.transform.position.x - transform.position.x) - playerEdge));
        UpdateTongueVisual(0.2f);
        tongue.color = new Color(0.75f, 0.25f, 0.35f, 0.7f);
        sprite.color = new Color(1f, 0.8f, 0.25f);
        GameFeel.Play(GameFeel.Sound.EnemyWindup);
    }

    void StartTongueExtension()
    {
        phase = Phase.TongueExtend;
        phaseStart = Time.time;
        phaseEnd = Time.time + tongueTargetLength / Mathf.Max(0.1f, tongueExtendSpeed);
        tongue.color = new Color(0.9f, 0.25f, 0.35f, 1f);
        sprite.color = enemy.data.bodyColor;
        GameFeel.Play(GameFeel.Sound.Swing);
    }

    void UpdateTongueExtension()
    {
        float length = Mathf.Min(tongueTargetLength, (Time.time - phaseStart) * tongueExtendSpeed);
        UpdateTongueVisual(length);

        if (PlayerInTongueReach(length))
        {
            if (player.IsInvincible)
            {
                MissTongue();
                return;
            }

            if (playerParry != null && playerParry.IsParrying)
            {
                bool exhausted = enemy.TakeParry(attackDirection);
                if (exhausted || enemy.CurrentState == Enemy.State.Defeated)
                {
                    EndEverything();
                    return;
                }
                StartMeleeRecover();
                return;
            }

            phase = Phase.TonguePull;
            phaseEnd = Time.time + tonguePullTime;
            return;
        }

        if (Time.time >= phaseEnd) MissTongue();
    }

    void UpdateTonguePull()
    {
        if (player.IsInvincible)
        {
            MissTongue();
            return;
        }

        float dx = transform.position.x - player.transform.position.x;
        float distance = Mathf.Abs(dx);
        float direction = dx >= 0f ? 1f : -1f;
        attackDirection = -direction;
        UpdateTongueVisual(distance);

        if (distance <= meleeRange)
        {
            StartMeleeTelegraph();
            return;
        }

        player.Shove(direction * tonguePullSpeed, 0.12f);
        if (Time.time >= phaseEnd) MissTongue();
    }

    void StartMeleeTelegraph()
    {
        phase = Phase.MeleeTelegraph;
        phaseEnd = Time.time + Mathf.Max(0.05f, meleeTelegraphTime);
        attackDirection = player.transform.position.x >= transform.position.x ? 1f : -1f;
        HideTongue();
        SetWarning(transform.position.x + attackDirection * (body.bounds.extents.x + meleeRange / 2f),
            transform.position.y, new Vector2(meleeRange, meleeHeight),
            new Color(1f, 0.2f, 0.12f, 0.5f));
        sprite.color = new Color(1f, 0.8f, 0.25f);
        GameFeel.Play(GameFeel.Sound.EnemyWindup);
    }

    void DoMelee()
    {
        HideWarning();
        phase = Phase.MeleeRecover;
        phaseEnd = Time.time + 0.6f;
        sprite.color = enemy.data.bodyColor;
        GameFeel.Play(GameFeel.Sound.EnemySwing);

        if (!PlayerInMeleeRange())
        {
            bool exhausted = enemy.TakeWhiff(attackDirection);
            if (exhausted) EndEverything();
            return;
        }

        if (player.IsInvincible)
        {
            bool exhausted = enemy.TakeWhiff(attackDirection);
            if (exhausted) EndEverything();
            return;
        }

        if (playerParry != null && playerParry.IsParrying)
        {
            bool parriedOut = enemy.TakeParry(attackDirection);
            if (parriedOut || enemy.CurrentState == Enemy.State.Defeated) EndEverything();
            return;
        }

        playerHealth.TakeDamage(meleeDamage, attackDirection);
    }

    void MissTongue()
    {
        HideTongue();
        phase = Phase.MeleeRecover;
        phaseEnd = Time.time + 0.45f;
        bool exhausted = enemy.TakeWhiff(attackDirection);
        if (exhausted) EndEverything();
    }

    void StartMeleeRecover()
    {
        HideTongue();
        phase = Phase.MeleeRecover;
        phaseEnd = Time.time + 0.6f;
    }

    bool PlayerInTongueReach(float length)
    {
        if (length <= 0f) return false;
        float mouthX = transform.position.x + attackDirection * body.bounds.extents.x;
        float tipX = mouthX + attackDirection * length;
        float minX = Mathf.Min(mouthX, tipX);
        float maxX = Mathf.Max(mouthX, tipX);
        float mouthY = transform.position.y + 0.1f;
        return playerBody.bounds.max.x >= minX && playerBody.bounds.min.x <= maxX
               && playerBody.bounds.max.y >= mouthY - 0.15f
               && playerBody.bounds.min.y <= mouthY + 0.15f;
    }

    bool PlayerInMeleeRange()
    {
        Bounds p = playerBody.bounds;
        float dx = (player.transform.position.x - transform.position.x) * attackDirection;
        float verticalDistance = Mathf.Abs(p.center.y - body.bounds.center.y);
        return dx >= 0f && dx <= body.bounds.extents.x + meleeRange + p.extents.x
               && verticalDistance <= meleeHeight;
    }

    bool PlayerInBounds(Bounds bounds)
    {
        return playerBody.bounds.Intersects(bounds);
    }

    float PushDirectionFromBoss()
    {
        return player.transform.position.x >= transform.position.x ? 1f : -1f;
    }

    void FinishAttack()
    {
        phase = Phase.Idle;
        nextAttackTime = Time.time + GetAttackDelay(attackCooldown);
        enemy.brainPaused = true;
        sprite.color = enemy.data.bodyColor;
        rb.linearVelocity = new Vector2(0f, rb.linearVelocity.y);
        HideAttackVisuals();
    }

    void UpdateEnrage()
    {
        bool shouldEnrage = enemy.HealthFraction < enrageHealthThreshold;
        if (shouldEnrage && !enraged)
        {
            enraged = true;
            nextAttackTime = Mathf.Min(nextAttackTime,
                Time.time + GetAttackDelay(attackCooldown));
            nextSteamPuff = Time.time;
        }

        if (enraged && Time.time >= nextSteamPuff)
        {
            SpawnSteamPuff();
            nextSteamPuff = Time.time + Mathf.Max(0.05f, steamPuffInterval);
        }

        UpdateSteamPuffs();
    }

    float GetAttackDelay(float delay)
    {
        float multiplier = enraged ? Mathf.Clamp(enragedCooldownMultiplier, 0.1f, 1f) : 1f;
        return Mathf.Max(0f, delay) * multiplier;
    }

    void SpawnSteamPuff()
    {
        GameObject go = new GameObject("PrincipleSteam");
        SpriteRenderer puffRenderer = go.AddComponent<SpriteRenderer>();
        puffRenderer.sprite = GetDiscSprite();
        puffRenderer.sortingOrder = sprite.sortingOrder + 3;
        puffRenderer.color = new Color(0.9f, 0.95f, 1f, 0.75f);

        Vector3 position = new Vector3(body.bounds.center.x, body.bounds.max.y + steamHeadOffset,
            transform.position.z);
        go.transform.position = position;
        steamPuffs.Add(new SteamPuff
        {
            gameObject = go,
            startPosition = position,
            startTime = Time.time,
            lifetime = Mathf.Max(0.1f, steamPuffLifetime),
            size = Mathf.Max(0.05f, steamPuffSize) * Random.Range(0.75f, 1.25f),
            horizontalDrift = Random.Range(-0.45f, 0.45f)
        });
    }

    void UpdateSteamPuffs()
    {
        for (int i = steamPuffs.Count - 1; i >= 0; i--)
        {
            SteamPuff puff = steamPuffs[i];
            if (puff.gameObject == null)
            {
                steamPuffs.RemoveAt(i);
                continue;
            }

            float progress = Mathf.Clamp01((Time.time - puff.startTime) / puff.lifetime);
            puff.gameObject.transform.position = puff.startPosition
                + new Vector3(puff.horizontalDrift * progress, 0.8f * progress, 0f);
            float scale = puff.size * Mathf.Lerp(0.55f, 1.4f, progress);
            puff.gameObject.transform.localScale = new Vector3(scale, scale, 1f);
            SpriteRenderer puffRenderer = puff.gameObject.GetComponent<SpriteRenderer>();
            Color color = puffRenderer.color;
            color.a = 0.75f * (1f - progress);
            puffRenderer.color = color;

            if (progress >= 1f)
            {
                Destroy(puff.gameObject);
                steamPuffs.RemoveAt(i);
            }
        }
    }

    void OnEnemyHit(float amount, float power)
    {
        if (power < 2f || (phase != Phase.StompTelegraph && phase != Phase.TongueTelegraph
                            && phase != Phase.TongueExtend && phase != Phase.MeleeTelegraph)) return;

        HideAttackVisuals();
        phase = Phase.MeleeRecover;
        phaseEnd = Time.time + 0.5f;
        enemy.brainPaused = true;
        sprite.color = enemy.data.bodyColor;
    }

    void EndEverything()
    {
        phase = Phase.Idle;
        enemy.brainPaused = false;
        HideAttackVisuals();
        ClearShockwaves();
        ClearSteamPuffs();
    }

    void HideAttackVisuals()
    {
        HideWarning();
        HideTongue();
    }

    Transform MakeWarning()
    {
        GameObject go = new GameObject("PrincipalAttackWarning");
        go.transform.SetParent(transform, false);
        SpriteRenderer sr = go.AddComponent<SpriteRenderer>();
        sr.sprite = GetCenterPixelSprite();
        sr.sortingOrder = sprite.sortingOrder + 2;
        sr.enabled = false;
        return go.transform;
    }

    SpriteRenderer MakeTongue()
    {
        GameObject go = new GameObject("PrincipalTongue");
        go.transform.SetParent(transform, false);
        SpriteRenderer sr = go.AddComponent<SpriteRenderer>();
        sr.sprite = GetPixelSprite();
        sr.sortingOrder = sprite.sortingOrder + 1;
        sr.enabled = false;
        return sr;
    }

    void SetWarning(float x, float y, Vector2 size, Color color)
    {
        warning.position = new Vector3(x, y, 0f);
        warning.localScale = new Vector3(size.x, size.y, 1f);
        SpriteRenderer sr = warning.GetComponent<SpriteRenderer>();
        sr.color = color;
        sr.enabled = true;
    }

    void HideWarning()
    {
        if (warning != null) warning.GetComponent<SpriteRenderer>().enabled = false;
    }

    void UpdateTongueVisual(float length)
    {
        tongue.transform.localPosition = new Vector3(attackDirection * body.bounds.extents.x, 0.1f, 0f);
        tongue.transform.localScale = new Vector3(attackDirection * Mathf.Max(0.01f, length), 0.18f, 1f);
        tongue.enabled = length > 0f;
    }

    void HideTongue()
    {
        if (tongue != null) tongue.enabled = false;
    }

    void ClearShockwaves()
    {
        for (int i = 0; i < shockwaves.Count; i++)
            if (shockwaves[i].gameObject != null) Destroy(shockwaves[i].gameObject);
        shockwaves.Clear();
    }

    void ClearSteamPuffs()
    {
        for (int i = 0; i < steamPuffs.Count; i++)
            if (steamPuffs[i].gameObject != null) Destroy(steamPuffs[i].gameObject);
        steamPuffs.Clear();
    }

    static Sprite GetPixelSprite()
    {
        if (pixelSprite == null)
        {
            Texture2D texture = new Texture2D(1, 1);
            texture.SetPixel(0, 0, Color.white);
            texture.Apply();
            pixelSprite = Sprite.Create(texture, new Rect(0f, 0f, 1f, 1f),
                new Vector2(0f, 0.5f), 1f);
        }
        return pixelSprite;
    }

    static Sprite GetDiscSprite()
    {
        if (discSprite == null)
        {
            const int size = 32;
            Texture2D texture = new Texture2D(size, size);
            texture.filterMode = FilterMode.Bilinear;
            float center = (size - 1) / 2f;
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float dx = (x - center) / (size / 2f);
                    float dy = (y - center) / (size / 2f);
                    float distance = Mathf.Sqrt(dx * dx + dy * dy);
                    texture.SetPixel(x, y, new Color(1f, 1f, 1f, Mathf.Clamp01((1f - distance) * size / 2f)));
                }
            }
            texture.Apply();
            discSprite = Sprite.Create(texture, new Rect(0f, 0f, size, size),
                new Vector2(0.5f, 0.5f), size);
        }
        return discSprite;
    }

    static Sprite GetCenterPixelSprite()
    {
        if (centerPixelSprite == null)
            centerPixelSprite = Sprite.Create(GetPixelSprite().texture, new Rect(0f, 0f, 1f, 1f),
                new Vector2(0.5f, 0.5f), 1f);
        return centerPixelSprite;
    }
}
