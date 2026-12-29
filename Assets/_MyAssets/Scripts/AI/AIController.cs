using TMPro;
using UnityEngine;
using UnityEngine.AI;

// Guard AI. Behavior lives in the state classes under AI/States; this class
// owns the components and tuning values, the shared helpers the states use
// (detection, rotation, shooting), and the public API other systems call.
public class AIController : MonoBehaviour, IShootable, IPointOfInterest
{
    // ============================
    // Component References
    // ============================

    internal NavMeshAgent agent;
    public Animator animator;
    InventoryManager inventoryManager;
    internal Transform mTransform;

    // ============================
    // Health
    // ============================

    public float currentHealth { get; private set; }
    [Header("Health")]
    [Min(1f), Tooltip("Starting and maximum health for this guard.")]
    public float maxHealth = 100f;

    // ============================
    // Waypoints
    // ============================

    [Header("Patrol Waypoints")]
    [Space(5)]
    [Min(0), Tooltip("Index into the waypoints array where patrol begins or currently points.")]
    public int index;
    [Tooltip("Ordered patrol route the guard walks while unalerted.")]
    public Waypoint[] waypoints;

    // ============================
    // State Machine
    // ============================

    [Header("State")]
    [Space(5)]
    [SerializeField, Tooltip("Read only. Shows the active state for debugging.")]
    private string currentStateName;
    public bool isDead;
    public bool isSpottedDead;

    internal PatrolState patrolState;
    internal CautionState cautionState;
    internal CombatState combatState;
    internal SearchState searchState;
    internal GrabbedState grabbedState;

    public AIState CurrentState { get; private set; }

    // True from the moment the guard is alerted until the alarm runs out.
    public bool isAgressive => CurrentState != null && CurrentState.IsAlerted;

    // ============================
    // Timers
    // ============================

    [Header("Alert Timers")]
    [Space(5)]
    [Min(0f), Tooltip("Remaining seconds before an alerted guard stands down and returns to patrol.")]
    public float alarmTimer;
    [Min(0f), Tooltip("Duration of the initial '?!/caution' pause when first reacting to a stimulus or between bursts.")]
    public float cautionTimerNormal = .7f;
    const float AlarmDuration = 25f;

    // ============================
    // Movement & Vision
    // ============================

    [Header("Movement & Vision")]
    [Space(5)]
    [Min(0f), Tooltip("NavMeshAgent speed while patrolling.")]
    public float normalSpeed = 2;
    [Min(0f), Tooltip("NavMeshAgent speed while alerted (chasing or searching).")]
    public float aggressiveSpeed = 4;
    [Min(0.01f), Tooltip("Time factor controlling how quickly the guard rotates toward targets or waypoint look angles.")]
    public float rotateSpeed = .5f;
    [Min(0f), Tooltip("Maximum distance in meters at which the guard can detect points of interest.")]
    public float fovRadius = 20;
    [Range(0f, 180f), Tooltip("Half-angle in degrees of the forward vision cone.")]
    public float fovAngle = 45;
    [Min(0f), Tooltip("Minimum seconds between broad-phase OverlapSphere detection scans (0 runs every frame).")]
    public float detectionInterval = 0.1f;

    // ============================
    // Combat
    // ============================

    [Header("Attack Attributes")]
    [Space(5)]
    [SerializeField, Min(0f), Tooltip("Damage dealt per shot fired by this guard.")]
    private float damageAmount = 10f;
    [Min(0f), Tooltip("Random spread applied to enemy weapon shots.")]
    public float weaponSpread = .3f;
    [Min(1), Tooltip("Shots fired before triggering a reload animation.")]
    public int magBullets = 40;
    [Min(0), Tooltip("Counter tracking how many times the guard has struggled while grabbed.")]
    public int timesStruggle;
    float lastCautionPlayed;

    public float DamageAmount
    {
        get { return damageAmount; }
        set { damageAmount = value; }
    }

    [Min(0f), Tooltip("Distance in meters at which the guard stops chasing and begins firing.")]
    public float attackDistance = 5;
    internal Vector3 lastKnownPosition;
    internal Vector3 lastKnownDirection;
    Controller currentTarget;
    LayerMask controllerLayer;
    LayerMask ignoreForDetection;

    public bool HasTarget => currentTarget != null;
    public float SqrAttackDistance => sqrAttackDistance;

    // ============================
    // UI
    // ============================

    [Header("Alert Indicator UI")]
    [Space(5)]
    [Tooltip("World-space text displaying '?' or '?!' above the guard.")]
    public TextMeshPro emotionText;
    [Tooltip("Root GameObject toggled active when showing an alert icon.")]
    public GameObject emotionObj;

    // ============================
    // Audio
    // ============================

    [Header("Sound Attributes")]
    [Space(5)]
    [SerializeField] private AudioSource hitSoundSource;
    [SerializeField] private AudioClip[] hitSoundClips;

    // ============================
    // Shooting
    // ============================

    [Header("Shooting")]
    [Space(5)]
    [Min(0.01f), Tooltip("Seconds between individual shots within a firing burst.")]
    public float fireRate = .1f;
    [Tooltip("Optional muzzle flash particle effect played when firing.")]
    public ParticleSystem muzzleFire;

    // ============================
    // Search / Scan
    // ============================

    [Header("Scan Settings")]
    [Space(5)]
    [Min(0f), Tooltip("Minimum seconds spent scanning a direction during SearchState.")]
    public float minScanTime = 1;
    [Min(0f), Tooltip("Maximum seconds spent scanning a direction during SearchState.")]
    public float maxScanTime = 3;

    // ============================
    // Detection
    // ============================

    [Header("Detection & Effects")]
    [Space(5)]
    [Tooltip("Transform used by other guards to identify this guard as a point of interest (e.g., when dead).")]
    public Transform poiTransform;
    [Tooltip("True once this guard has positively detected a point of interest via raycast.")]
    public bool spotted;
    [Tooltip("Object pool key for the impact effect spawned when this guard is shot.")]
    public string hitFx = "blood";

    // ============================
    // Physics Buffers (NonAlloc)
    // ============================

    static readonly Collider[] detectionBuffer = new Collider[16];

    // ============================
    // Animator Hashes
    // ============================

    static readonly int hashIsInteracting = Animator.StringToHash("isInteracting");
    internal static readonly int hashCanRotate = Animator.StringToHash("canRotate");
    static readonly int hashIsAggressive = Animator.StringToHash("isAggressive");
    static readonly int hashIsCaution = Animator.StringToHash("isCaution");
    internal static readonly int hashMovement = Animator.StringToHash("movement");
    static readonly int hashGrabDeath = Animator.StringToHash("grab_death");
    static readonly int hashCaution = Animator.StringToHash("caution");
    static readonly int hashReload = Animator.StringToHash("Reload");
    static readonly int hashReloadBody = Animator.StringToHash("Reload_Body");
    static readonly int hashGrabStart = Animator.StringToHash("e_grab_start");
    static readonly int hashGrabCancel = Animator.StringToHash("e_grab_cancel");

    // ============================
    // Cached Values
    // ============================

    float cachedFovAngleCos;
    float cachedSqrFovRadius;
    float sqrAttackDistance;
    float nextDetectionTime;

    // ============================
    // Lifecycle
    // ============================

    private void Awake()
    {
        patrolState = new PatrolState(this);
        cautionState = new CautionState(this);
        combatState = new CombatState(this);
        searchState = new SearchState(this);
        grabbedState = new GrabbedState(this);
    }

    private void Start()
    {
        hitSoundSource = GetComponent<AudioSource>();
        agent = GetComponentInChildren<NavMeshAgent>();
        animator = GetComponentInChildren<Animator>();
        inventoryManager = GetComponentInChildren<InventoryManager>();
        mTransform = transform;

        animator.applyRootMotion = false;
        controllerLayer = 1 << 9;
        ignoreForDetection = ~(1 << 12 | 1 << 13);
        currentHealth = maxHealth;

        RefreshCachedDetectionValues();
        // Stagger initial detection scans across guards so they do not all query physics on the same frame.
        nextDetectionTime = detectionInterval > 0f ? Time.time + Random.Range(0f, detectionInterval) : 0f;

        if (CurrentState == null)
            ChangeState(patrolState);
    }

    private void OnValidate()
    {
        RefreshCachedDetectionValues();
    }

    void RefreshCachedDetectionValues()
    {
        cachedFovAngleCos = Mathf.Cos(fovAngle * Mathf.Deg2Rad);
        cachedSqrFovRadius = fovRadius * fovRadius;
        sqrAttackDistance = attackDistance * attackDistance;
    }

    private void Update()
    {
        float delta = Time.deltaTime;

        if (currentHealth <= 0)
        {
            Die();
            return;
        }

        if (CurrentState == grabbedState)
            return;

        if (animator.GetBool(hashIsInteracting))
        {
            agent.isStopped = true;
            if (animator.GetBool(hashCanRotate))
                LookAtLastKnownPosition(delta);
            return;
        }

        animator.SetBool(hashIsAggressive, isAgressive);
        animator.SetBool(hashIsCaution, CurrentState == cautionState);

        bool wasAlerted = isAgressive;
        CurrentState.Tick(delta);

        if (wasAlerted)
            TickAlarm(delta);
    }

    // ============================
    // State Machine
    // ============================

    internal void ChangeState(AIState next)
    {
        if (next == CurrentState)
            return;

        AIState previous = CurrentState;
        previous?.Exit();
        CurrentState = next;
        currentStateName = next.GetType().Name;
        next.Enter(previous);
    }

    void TickAlarm(float delta)
    {
        if (alarmTimer > 0)
        {
            alarmTimer -= delta;
            return;
        }

        alarmTimer = 0;
        currentTarget = null;
        ChangeState(patrolState);
    }

    internal void EnterCaution(float duration, float delta, bool crossfadeToState = true)
    {
        cautionState.SetDuration(duration);

        if (crossfadeToState && CurrentState != grabbedState)
            animator.CrossFade(hashCaution, 0.2f);

        animator.SetFloat(hashMovement, 0, 0.1f, delta);
        ChangeState(cautionState);
    }

    void Die()
    {
        animator.Play(hashGrabDeath);
        isDead = true;
        enabled = false;
    }

    // ============================
    // Shared Helpers For States
    // ============================

    internal void LookAtLastKnownPosition(float delta)
    {
        RotateTowards(lastKnownPosition - mTransform.position, delta);
    }

    internal void RotateTowards(Vector3 dir, float delta)
    {
        dir.y = 0;
        if (dir == Vector3.zero)
            dir = mTransform.forward;

        Quaternion targetRot = Quaternion.LookRotation(dir);
        mTransform.rotation = Quaternion.Slerp(mTransform.rotation, targetRot, delta / rotateSpeed);
        agent.updateRotation = false;
    }

    internal bool CanSeeTarget()
    {
        return currentTarget != null && RaycastToTarget(currentTarget);
    }

    // Called when the player breaks line of sight. Remembers which way they
    // were heading so the search starts by looking that way.
    internal void LoseTarget()
    {
        lastKnownDirection = (currentTarget.mTransform.position - lastKnownPosition).normalized;
        currentTarget = null;
    }

    internal void FireWeapon()
    {
        if (inventoryManager == null || inventoryManager.currentWeaponHook == null)
            return;

        GameReferences.RaycastShoot(mTransform, inventoryManager.currentWeaponHook, damageAmount);
        inventoryManager.currentWeaponHook.Shoot();
    }

    internal void PlayReload()
    {
        animator.CrossFade(hashReload, 0.2f);
        animator.CrossFade(hashReloadBody, 0.2f);
    }

    // ============================
    // Detection (NonAlloc)
    // ============================

    /// <summary>
    /// Validates line of sight to a candidate <see cref="IPointOfInterest"/> inside the vision cone:
    /// 1. Checks the forward dot product against <see cref="cachedFovAngleCos"/> (half-angle <see cref="fovAngle"/>).
    /// 2. Casts a ray from eye height (y + 1m) using <see cref="ignoreForDetection"/> (excluding layers 12 and 13).
    /// 3. Confirms the ray hit an <see cref="IPointOfInterest"/> and notifies it via <see cref="IPointOfInterest.OnDetect"/>.
    /// </summary>
    bool RaycastToTarget(IPointOfInterest poi)
    {
        Transform targetTransform = poi.GetTransform();
        if (targetTransform == null)
            return false;

        Vector3 toTarget = targetTransform.position - mTransform.position;
        float sqrDist = toTarget.sqrMagnitude;
        // Early-out using squared distance before taking a square root for normalization.
        if (sqrDist <= 0.0001f || sqrDist > cachedSqrFovRadius)
            return false;

        float dist = Mathf.Sqrt(sqrDist);
        Vector3 dir = toTarget / dist;

        // Fast angle check using dot product instead of Vector3.Angle
        float dot = Vector3.Dot(mTransform.forward, dir);
        if (dot < cachedFovAngleCos)
            return false;

        Vector3 origin = mTransform.position;
        origin.y += 1;

        // Cap raycast length to the target distance (clamped to fovRadius) instead of casting 100m.
        float rayDistance = Mathf.Min(dist + 0.5f, fovRadius);
        if (!Physics.Raycast(origin, dir, out RaycastHit hit, rayDistance, ignoreForDetection))
            return false;

        // Avoid a redundant GetComponentInParent lookup when the ray hits the candidate POI directly.
        IPointOfInterest pointOfInterest =
            (hit.transform == targetTransform || hit.transform.IsChildOf(targetTransform))
                ? poi
                : hit.transform.GetComponentInParent<IPointOfInterest>();
        if (pointOfInterest == null)
            return false;

        spotted = true;
        return pointOfInterest.OnDetect(this);
    }

    /// <summary>
    /// Broad-phase vision check: queries colliders on <see cref="controllerLayer"/> within
    /// <see cref="fovRadius"/> into the shared <see cref="detectionBuffer"/>, skips self, and runs
    /// <see cref="RaycastToTarget"/> until a point of interest is positively detected.
    /// Throttled by <see cref="detectionInterval"/> to avoid redundant per-frame physics overlap queries.
    /// </summary>
    internal void HandleDetection()
    {
        if (detectionInterval > 0f)
        {
            if (Time.time < nextDetectionTime)
                return;
            nextDetectionTime = Time.time + detectionInterval;
        }

        int count = Physics.OverlapSphereNonAlloc(mTransform.position, fovRadius, detectionBuffer, controllerLayer);

        for (int i = 0; i < count; i++)
        {
            IPointOfInterest poi = detectionBuffer[i].transform.GetComponentInParent<IPointOfInterest>();
            if (poi != null && poi.GetTransform() != poiTransform)
            {
                if (RaycastToTarget(poi))
                    break;
            }
        }
    }

    private void OnDrawGizmosSelected()
    {
        Vector3 origin = transform.position + Vector3.up;
        Gizmos.color = isAgressive ? Color.red : Color.yellow;
        Gizmos.DrawWireSphere(origin, fovRadius);

        Vector3 leftBoundary = Quaternion.Euler(0f, -fovAngle, 0f) * transform.forward * fovRadius;
        Vector3 rightBoundary = Quaternion.Euler(0f, fovAngle, 0f) * transform.forward * fovRadius;
        Gizmos.DrawLine(origin, origin + leftBoundary);
        Gizmos.DrawLine(origin, origin + rightBoundary);
    }

    // ============================
    // Public API — Player Detection
    // ============================

    /// <summary>
    /// Called by the player's <see cref="IPointOfInterest.OnDetect"/> when spotted in the vision cone.
    /// Refreshes the alarm timer, locks onto the player, records their position, and enters CautionState.
    /// </summary>
    public void OnDetectPlayer(Controller targetPlayer)
    {
        alarmTimer = AlarmDuration;
        currentTarget = targetPlayer;
        lastKnownPosition = currentTarget.transform.position;
        SetToCautiousState();
    }

    /// <summary>
    /// Transitions an unalerted guard into the "?!" CautionState (or flags GrabbedState as alerted)
    /// and broadcasts the last known position to nearby guards within 15m.
    /// </summary>
    public void SetToCautiousState(bool force = false)
    {
        if (isAgressive && !force)
            return;

        emotionText.text = "?!";
        emotionObj.SetActive(true);
        alarmTimer = AlarmDuration;

        // Switch state before alerting others: the alert also reaches this
        // guard, and being alerted already is what stops it from recursing.
        if (CurrentState == grabbedState)
            grabbedState.MarkAlerted();
        else
            EnterCaution(cautionTimerNormal, Time.deltaTime);

        GameReferences.UpdateLastKnownPositionOfCloseby(lastKnownPosition, 15);
    }

    public void UpdateLastKnowPosition(Vector3 newPosition)
    {
        if (currentTarget != null)
            return;

        lastKnownPosition = newPosition;

        if (!isAgressive || Time.realtimeSinceStartup - lastCautionPlayed > 4)
        {
            lastCautionPlayed = Time.realtimeSinceStartup;
            SetToCautiousState();
        }
    }

    // ============================
    // Public API — Grab System
    // ============================

    public void StartGrab(Vector3 tp, Quaternion targetRotation)
    {
        agent.enabled = false;
        mTransform.position = tp;
        ChangeState(grabbedState);
        animator.Play(hashGrabStart);
        mTransform.rotation = targetRotation;

        emotionText.text = "?!";
        emotionObj.SetActive(true);

        GameReferences.UpdateLastKnownPositionOfCloseby(mTransform.position, 2);
    }

    public void KillByGrab()
    {
        Die();
    }

    public void StopGrab(Controller target)
    {
        currentTarget = target;
        lastKnownPosition = currentTarget.mTransform.position;
        agent.enabled = true;
        agent.updateRotation = true;
        animator.Play(hashGrabCancel);
        EnterCaution(cautionTimerNormal, Time.deltaTime, false);
    }

    // ============================
    // IShootable Implementation
    // ============================

    public void OnHit()
    {
    }

    public string GetHitFx()
    {
        return hitFx;
    }

    public void OnHit(float dmgAmt)
    {
        currentHealth -= dmgAmt;
        currentHealth = Mathf.Max(currentHealth, 0);

        if (hitSoundSource != null && hitSoundClips != null && hitSoundClips.Length > 0)
        {
            int clipIndex = Random.Range(0, hitSoundClips.Length);
            hitSoundSource.clip = hitSoundClips[clipIndex];
            hitSoundSource.Play();
        }

        UpdateLastKnowPosition(mTransform.position);
    }

    // ============================
    // IPointOfInterest Implementation
    // ============================

    public bool OnDetect(AIController aIController)
    {
        if (!isDead)
            return false;

        if (!isSpottedDead)
        {
            aIController.emotionText.text = "?";
            aIController.emotionObj.SetActive(true);
            aIController.UpdateLastKnowPosition(mTransform.position);
            isSpottedDead = true;
        }

        return true;
    }

    public Transform GetTransform()
    {
        return poiTransform;
    }
}

[System.Serializable]
public class Waypoint
{
    [Tooltip("World transform the guard walks to for this patrol stop.")]
    public Transform targetPosition;
    [Tooltip("Euler rotation the guard turns toward while waiting at this waypoint.")]
    public Vector3 lookEulers;
    [Min(0f), Tooltip("Seconds to wait at this waypoint before advancing to the next one.")]
    public float waitTime;
}
