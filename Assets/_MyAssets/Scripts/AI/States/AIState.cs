/// <summary>
/// Base class for guard stealth AI states. <see cref="AIController"/> owns one instance of each
/// state and transitions between them via <see cref="AIController.ChangeState"/>.
///
/// Stealth alert state flow:
/// - <see cref="PatrolState"/> (unalerted): walks waypoints and scans the vision cone.
/// - <see cref="CautionState"/> (alerted): brief "?!" reaction on spotting the player, hearing a
///   nearby alert, or pausing between weapon bursts; transitions to Combat if a target is tracked
///   or Search otherwise.
/// - <see cref="CombatState"/> (alerted): chases and fires in bursts while line of sight holds;
///   drops into SearchState when sight is broken.
/// - <see cref="SearchState"/> (alerted): investigates the last known position and scans nearby
///   NavMesh points until re-acquiring the player or the alarm timer expires back to PatrolState.
/// - <see cref="GrabbedState"/>: held in player CQC; preserves alerted status if alerted before
///   or during the grab.
/// </summary>
public abstract class AIState
{
    protected readonly AIController ai;

    protected AIState(AIController ai)
    {
        this.ai = ai;
    }

    /// <summary>
    /// True while the guard is in an alerted stealth state (Caution, Combat, Search, or alerted Grabbed).
    /// The alarm countdown only ticks while alerted, and nearby alert broadcasts skip guards already hunting.
    /// </summary>
    public virtual bool IsAlerted => false;

    public virtual void Enter(AIState previous) { }
    public abstract void Tick(float delta);
    public virtual void Exit() { }
}
