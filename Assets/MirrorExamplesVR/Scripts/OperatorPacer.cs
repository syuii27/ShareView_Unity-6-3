using UnityEngine;

// The operator's view changes once per replay step (12 to 15 a second), the participant's every rendered frame, so a
// cue fed the steps as they come jumps when the operator turns and glides when the participant does. Each step is laid
// out evenly over the frames up to the next one, timed by the steps' own arrivals, and what is left passes on to the
// next. Nothing is predicted, so the cue never runs past the operator, and live data works the same.
public sealed class OperatorPacer
{
    private const float IntervalWeight = 0.2f;
    private Quaternion shown, received, pending;   // pending: the turn still to show, in the view's own frame
    private float interval, sinceStep, rate;

    // How far the latest step to arrive turned the operator's view, in degrees.
    public float StepDeg { get; private set; }

    public void Reset(Quaternion op)
    {
        shown = received = op;
        pending = Quaternion.identity;
        interval = sinceStep = rate = 0f;
        StepDeg = 0f;
    }

    // The operator's view to use this frame; arrived: a step came in this frame and op is its view.
    public Quaternion Advance(Quaternion op, bool arrived, float dt)
    {
        sinceStep += dt;
        if (arrived)
        {
            interval = interval > 0f ? Mathf.Lerp(interval, sinceStep, IntervalWeight) : sinceStep;
            sinceStep = 0f;
            StepDeg = Degrees(Quaternion.Inverse(received) * op);
            pending = Quaternion.Normalize(pending * Quaternion.Inverse(received) * op);
            received = op;
            rate = interval > 0f ? Degrees(pending) / interval : 0f;
        }
        // Until a second step gives an interval, the whole step goes at once.
        Quaternion part = Limited(pending, interval > 0f ? rate * dt : float.PositiveInfinity);
        shown = Quaternion.Normalize(shown * part);
        pending = Quaternion.Normalize(Quaternion.Inverse(part) * pending);
        return shown;
    }

    // At most maxDeg of turn, about its own axis. Quaternion.Angle, RotateTowards and Slerp take turns under about
    // 0.16 degrees for none, and a frame's share of a step is often that small.
    private static Quaternion Limited(Quaternion turn, float maxDeg)
    {
        float deg = Degrees(turn);
        if (deg <= maxDeg) { return turn; }
        Vector3 axis = new Vector3(turn.x, turn.y, turn.z) * (turn.w < 0f ? -1f : 1f);
        return Quaternion.AngleAxis(maxDeg, axis.normalized);
    }

    private static float Degrees(Quaternion turn)
    {
        return 2f * Mathf.Atan2(new Vector3(turn.x, turn.y, turn.z).magnitude, Mathf.Abs(turn.w)) * Mathf.Rad2Deg;
    }
}
