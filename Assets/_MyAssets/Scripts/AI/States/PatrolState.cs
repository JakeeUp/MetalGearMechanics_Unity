using UnityEngine;

/// <summary>
/// Walks the guard's ordered <see cref="AIController.waypoints"/> loop:
/// 1. Navigates to the active waypoint's <see cref="Waypoint.targetPosition"/> via NavMeshAgent.
/// 2. Once within <see cref="UnityEngine.AI.NavMeshAgent.stoppingDistance"/> (compared using squared
///    distance to avoid square roots), stops moving and smoothly rotates toward <see cref="Waypoint.lookEulers"/>.
/// 3. Holds for <see cref="Waypoint.waitTime"/> seconds, then advances <see cref="AIController.index"/>
///    modulo the route length so the patrol loops indefinitely.
/// Detection runs at the start of every tick so spotting the player immediately interrupts patrol.
/// </summary>
public class PatrolState : AIState
{
    float waitTimer;
    int activeWaypointIndex = -1;

    public PatrolState(AIController ai) : base(ai) { }

    public override void Enter(AIState previous)
    {
        ai.agent.speed = ai.normalSpeed;
        ai.agent.isStopped = false;
        waitTimer = 0f;
        activeWaypointIndex = -1;
    }

    public override void Tick(float delta)
    {
        ai.HandleDetection();
        if (ai.CurrentState != this)
            return;

        if (ai.waypoints == null || ai.waypoints.Length == 0)
            return;

        // Clamp/wrap index in case it was edited out of bounds in the Inspector.
        if (ai.index < 0 || ai.index >= ai.waypoints.Length)
            ai.index = ((ai.index % ai.waypoints.Length) + ai.waypoints.Length) % ai.waypoints.Length;

        Waypoint waypoint = ai.waypoints[ai.index];
        if (waypoint == null || waypoint.targetPosition == null)
        {
            AdvanceWaypoint();
            return;
        }

        Vector3 waypointPos = waypoint.targetPosition.position;
        float sqrDis = (ai.mTransform.position - waypointPos).sqrMagnitude;
        float sqrStopDis = ai.agent.stoppingDistance * ai.agent.stoppingDistance;

        if (sqrDis > sqrStopDis)
        {
            ai.animator.SetFloat(AIController.hashMovement, 1, 0.1f, delta);
            ai.agent.updateRotation = true;

            if (activeWaypointIndex != ai.index || !ai.agent.hasPath)
            {
                activeWaypointIndex = ai.index;
                ai.agent.SetDestination(waypointPos);
            }
            return;
        }

        // Arrived at waypoint: face the configured look direction and wait before advancing.
        ai.animator.SetFloat(AIController.hashMovement, 0, 0.1f, delta);
        ai.agent.updateRotation = false;

        Quaternion targetRot = Quaternion.Euler(waypoint.lookEulers);
        ai.mTransform.rotation = Quaternion.Slerp(ai.mTransform.rotation, targetRot, delta / ai.rotateSpeed);

        waitTimer += delta;
        if (waitTimer >= waypoint.waitTime)
        {
            AdvanceWaypoint();
        }
    }

    void AdvanceWaypoint()
    {
        waitTimer = 0f;
        activeWaypointIndex = -1;
        ai.index = (ai.index + 1) % ai.waypoints.Length;
    }
}
