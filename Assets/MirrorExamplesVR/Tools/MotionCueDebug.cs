#if UNITY_EDITOR || DEVELOPMENT_BUILD
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.XR;

// A compares moving dots and lines; B and C compare Poisson and latitude-longitude star fields.
// C3 keeps head response independent of the gated operator motion. See docs/motion-cue-designs.md.
public enum MotionCueVariant { A1, A2, B1, B2, C1, C2, C3 }

// Comparison tool for the motion cue variants, kept apart from the experiment flow: it adds itself at Play start, no
// other script knows about it, and it does nothing until the right grip is pressed. Not in release builds.
// Right grip enters and leaves. Inside: A next variant, B previous; a switch restarts the segment, which also loops by
// itself. The index trigger steps the right stick through four uses: none, then gain (up and down) and threshold
// (left and right), then depth (up and down) and size of the cue-free centre (left and right), then the dots' offset
// limit (up and down) and the size of all marks (left and right).
public sealed class MotionCueDebug : MonoBehaviour
{
    // Tunable in the Inspector while the tool runs, and with the right stick. Gain and threshold are per variant (what
    // they mean: MotionCueModel.Frame); the rest is shared, so switching variants changes only the form.
    public int segmentStartStep = 780, segmentEndStep = 1170;   // recording 1, 60 to 90 s of replay at 13FPS
    public float[] thresholdDeg = { 2f, 2f, 2f, 2f, 2f, 2f, 2f };
    public float[] hopGain = { 0.6f, 0.6f, 0.6f, 0.6f, 0.6f, 0.6f, 0.6f };
    public int depthLevel = 2;   // index into DepthMetres
    public float centreDeg = 45f;   // diameter of the cue-free centre, see MotionCueView.Place
    public float offsetLimitDeg = 15f;   // see MotionCueModel.Frame
    public float sizeScale = 1f;   // dots, lines and stars
    public float starSpacingDeg = 10f;   // minimum spacing for B, target spacing for C

    private const int PointAMaskIndex = 5;
    private const float KeepProjectDotsOff = 1e6f, LabelSeconds = 2.5f, HintSeconds = 7f;
    private const float StickPushed = 0.7f, StickCentred = 0.3f;
    private const float TriggerNotch = 1f, LeastTrigger = 1f, MostTrigger = 8f;
    private const float GainNotch = 0.1f, LeastGain = 0.2f, MostGain = 1f;
    private const float DiameterNotch = 5f, LeastDiameter = 20f, MostDiameter = 90f;
    private const float LimitNotch = 1f, LeastLimit = 5f, MostLimit = 25f;
    private const float SizeNotch = 0.1f, LeastSize = 0.5f, MostSize = 2f;
    private const BindingFlags Hidden = BindingFlags.NonPublic | BindingFlags.Instance;
    private static readonly MotionCueVariant[] Variants = (MotionCueVariant[])System.Enum.GetValues(typeof(MotionCueVariant));
    private static readonly string[] Titles = {
        "A1 dots octagon", "A2 lines octagon", "B1 Poisson stars in the room", "B2 Poisson stars with motion",
        "C1 lat/lon grid in the room", "C2 lat/lon grid with motion", "C3 lat/lon grid with separate motion" };
    private static readonly float[] DepthMetres = { 0.1f, 0.2f, 0.3f, 0.4f, 0.5f, 0.6f, 0.7f, 0.8f, 0.9f, 1f, 1.5f, 2f, 2.5f, 3f };
    private static readonly string[] TuningNames = {
        "", "  [stick: k, threshold]", "  [stick: depth, centre]", "  [stick: limit, size]" };

    private readonly MotionCueModel model = new MotionCueModel();
    private readonly OperatorPacer pacer = new OperatorPacer();
    private MotionCueView view;
    private VRCanvasHUD hud;
    private VRHostCameraControl cam;
    private TMP_Dropdown mask;
    private FieldInfo indexField, playField, rotationField, hudADown, hudBDown;
    private MethodInfo unitsPerTan, trackedPose, replayEnded;
    private GameObject label;
    private TextMeshProUGUI labelText;
    private bool active, entering, gripDown, aDown, bDown, triggerDown, stickAway, rotationValid;
    private int current, lastIndex, savedMask, tuning;   // tuning: index into TuningNames
    private float savedThreshold, labelUntil;
    private Quaternion prevOp, prevPart, starAnchor = Quaternion.identity;
    private Canvas depthPlane;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Install()
    {
        var host = new GameObject("MotionCueDebug");
        DontDestroyOnLoad(host);
        host.AddComponent<MotionCueDebug>();
    }

    public void Toggle()
    {
        if (active) { Leave(); }
        else if (!entering) { StartCoroutine(Enter()); }
    }

    public void Next() { Show(current + 1); }

    public void Previous() { Show(current - 1); }

    private void Replay()
    {
        RestartSegment();
        AnchorStars();
        ShowLabel(Describe(), LabelSeconds);
    }

    // The room-fixed stars take the heading at this first frame as their frame and stay in the room from here on; the
    // segment's own restarts keep them in place. Pitch and roll are left out so the grid's poles stay vertical whatever
    // the head did when the variant was switched.
    private void AnchorStars()
    {
        starAnchor = Quaternion.Euler(0f, cam.subcamera.transform.eulerAngles.y, 0f);
    }

    // One notch per push: the stick has to come back to the centre before the next one counts.
    public void Stick(Vector2 value)
    {
        float size = value.magnitude;
        if (stickAway) { stickAway = size > StickCentred; return; }
        if (tuning == 0 || size < StickPushed) { return; }
        stickAway = true;
        bool upDown = Mathf.Abs(value.y) >= Mathf.Abs(value.x);
        int notches = (upDown ? value.y : value.x) > 0f ? 1 : -1;
        if (tuning == 1 && upDown) { AdjustGain(notches); }
        else if (tuning == 1) { AdjustTrigger(notches); }
        else if (tuning == 2 && upDown) { AdjustDepth(notches); }
        else if (tuning == 2) { AdjustCentre(notches); }
        else if (upDown) { AdjustLimit(notches); }
        else { AdjustSize(notches); }
    }

    public void NextTuning()
    {
        tuning = (tuning + 1) % TuningNames.Length;
        Announce();
    }

    public void AdjustTrigger(int notches)
    {
        if (MotionCueModel.RuleOf(Variants[current]) == MotionCueModel.Rule.StarsRoom) { return; }
        thresholdDeg[current] = Mathf.Clamp(thresholdDeg[current] + notches * TriggerNotch, LeastTrigger, MostTrigger);
        Announce();
    }

    public void AdjustGain(int notches)
    {
        if (MotionCueModel.RuleOf(Variants[current]) == MotionCueModel.Rule.StarsRoom) { return; }
        float changed = Mathf.Clamp(hopGain[current] + notches * GainNotch, LeastGain, MostGain);
        hopGain[current] = Mathf.Round(changed * 100f) / 100f;
        Announce();
    }

    public void AdjustDepth(int notches)
    {
        depthLevel = Mathf.Clamp(depthLevel + notches, 0, DepthMetres.Length - 1);
        ApplyDepth();
        Announce();
    }

    public void AdjustCentre(int notches)
    {
        centreDeg = Mathf.Clamp(centreDeg + notches * DiameterNotch, LeastDiameter, MostDiameter);
        Announce();
    }

    public void AdjustLimit(int notches)
    {
        if (!HasLimit(Variants[current])) { return; }
        offsetLimitDeg = Mathf.Clamp(offsetLimitDeg + notches * LimitNotch, LeastLimit, MostLimit);
        Announce();
    }

    public void AdjustSize(int notches)
    {
        float changed = Mathf.Clamp(sizeScale + notches * SizeNotch, LeastSize, MostSize);
        sizeScale = Mathf.Round(changed * 100f) / 100f;
        Announce();
    }

    private static bool HasLimit(MotionCueVariant variant)
    {
        MotionCueModel.Rule rule = MotionCueModel.RuleOf(variant);
        return rule == MotionCueModel.Rule.Turn || rule == MotionCueModel.Rule.Line;
    }

    private void Update()
    {
        InputDevice right = InputDevices.GetDeviceAtXRNode(XRNode.RightHand);
        bool grip = Pressed(right, CommonUsages.gripButton, ref gripDown);
        bool a = Pressed(right, CommonUsages.primaryButton, ref aDown);
        bool b = Pressed(right, CommonUsages.secondaryButton, ref bDown);
        bool trigger = Pressed(right, CommonUsages.triggerButton, ref triggerDown);
        if (grip) { Toggle(); }
        if (!active) { return; }
        if (a) { Next(); }
        if (b) { Previous(); }
        if (trigger) { NextTuning(); }
        Vector2 stick;
        right.TryGetFeatureValue(CommonUsages.primary2DAxis, out stick);
        Stick(stick);
    }

    private void LateUpdate()
    {
        if (!active) { return; }
        if (!cam.IsReplayPlaying) { Leave(); return; }
        // The HUD reads A and B too; a button it believes is already down does nothing there.
        hudADown.SetValue(hud, true);
        hudBDown.SetValue(hud, true);
        int index = (int)indexField.GetValue(cam);
        int end = Mathf.Min(segmentEndStep, cam.actionrecord.Numofactions(0) - 3);
        Vector2 u = Vector2.zero;
        Vector3 operatorStep = Vector3.zero;
        if (index < segmentStartStep || index >= end) { RestartSegment(); }
        else
        {
            Quaternion op = (Quaternion)rotationField.GetValue(cam), part = cam.subcamera.transform.rotation;
            bool arrived = index != lastIndex;
            if (rotationValid)
            {
                Quaternion shown = pacer.Advance(op, arrived, Time.deltaTime);
                u = MotionCueModel.RelativeStep(prevOp, shown, prevPart, part);
                operatorStep = MotionCueModel.OperatorStep(prevOp, shown, starAnchor);
                prevOp = shown;
                prevPart = part;
            }
            // The first step after a restart moves the view to the segment start, which is no motion.
            else if (arrived)
            {
                pacer.Reset(op);
                prevOp = op;
                prevPart = part;
                rotationValid = true;
            }
            lastIndex = index;
        }
        model.Frame(Time.deltaTime, u, operatorStep, thresholdDeg[current], hopGain[current], offsetLimitDeg);
        view.SetStars(model.Variant, starSpacingDeg);
        view.SizeScale = sizeScale;
        view.Draw(model, (float)unitsPerTan.Invoke(cam, null), Quaternion.Inverse(starAnchor) * cam.subcamera.transform.rotation,
            centreDeg);
        if (label.activeSelf && Time.time >= labelUntil) { label.SetActive(false); }
    }

    private static bool Pressed(InputDevice device, InputFeatureUsage<bool> usage, ref bool down)
    {
        bool now;
        device.TryGetFeatureValue(usage, out now);
        bool edge = now && !down;
        down = now;
        return edge;
    }

    private IEnumerator Enter()
    {
        hud = FindFirstObjectByType<VRCanvasHUD>();
        // A replay already running belongs to the experiment flow.
        if (hud == null || (hud.hostCamera != null && hud.hostCamera.IsReplayPlaying)) { yield break; }
        entering = true;
        hud.ButtonLocalReplay();
        float giveUp = Time.realtimeSinceStartup + 5f;
        while ((hud.hostCamera == null || !hud.hostCamera.localReplayMode) && Time.realtimeSinceStartup < giveUp) { yield return null; }
        entering = false;
        cam = hud.hostCamera;
        if (cam == null || !cam.localReplayMode)
        {
            Debug.LogWarning("MotionCueDebug: Local Replay did not start.");
            yield break;
        }
        if (view == null) { Prepare(); }
        tuning = 0;
        ApplyDepth();
        savedMask = mask.value;
        savedThreshold = cam.pointAThresholdDegPerSec;
        cam.pointAThresholdDegPerSec = KeepProjectDotsOff;
        mask.value = PointAMaskIndex;
        cam.PlaytheRecord();
        active = true;
        RestartSegment();
        AnchorStars();
        ShowLabel(Describe() + "\nA next  B prev  Grip exit\nTrigger: stick for k and threshold, depth and centre, limit and size, nothing", HintSeconds);
    }

    private void Prepare()
    {
        var type = typeof(VRHostCameraControl);
        mask = (TMP_Dropdown)type.GetField("mask", Hidden).GetValue(cam);
        indexField = type.GetField("index", Hidden);
        playField = type.GetField("play", Hidden);
        rotationField = type.GetField("TempRotation", Hidden);
        unitsPerTan = type.GetMethod("CueUnitsPerTan", Hidden);
        trackedPose = type.GetMethod("SetMainCameraTrackedPose", Hidden);
        replayEnded = type.GetMethod("OnLocalReplayEnded", Hidden);
        hudADown = typeof(VRCanvasHUD).GetField("prevAButton", Hidden);
        hudBDown = typeof(VRCanvasHUD).GetField("prevBButton", Hidden);
        view = new MotionCueView(cam.Image_Mask1.transform, cam.DotImagePrefab);
        BuildLabel();
    }

    private void Leave()
    {
        active = false;
        view.Hide();
        label.SetActive(false);
        // As in the early exits of a replay: with play false the camera's idle branch restores nothing itself.
        playField.SetValue(cam, false);
        trackedPose.Invoke(cam, new object[] { true });
        replayEnded.Invoke(cam, new object[] { false });
        cam.pointAThresholdDegPerSec = savedThreshold;
        mask.value = savedMask;
    }

    private void Show(int variant)
    {
        current = (variant % Variants.Length + Variants.Length) % Variants.Length;
        ApplyDepth();
        Replay();
    }

    // The cue plane is Image_Mask1, where the masks sit about 0.28 m away, scaled about the eye to the chosen distance,
    // so a cue keeps its canvas position and visual angle and only the disparity between the eyes changes.
    private void ApplyDepth()
    {
        Transform eye = GameObject.FindWithTag("MainCamera").transform, near = cam.Image_Mask1.transform;
        float nearMetres = Vector3.Dot(near.position - eye.position, eye.forward);
        float metres = DepthMetres[depthLevel], scale = metres / nearMetres;
        if (depthPlane == null) { depthPlane = NewDepthPlane(eye, near.gameObject.layer); }
        Transform plane = depthPlane.transform;
        plane.localPosition = eye.InverseTransformPoint(near.position) * scale;
        plane.localRotation = Quaternion.Inverse(eye.rotation) * near.rotation;
        plane.localScale = near.lossyScale * (scale / eye.lossyScale.x);
        // UI writes no depth, so draw order decides against the camera's own Canvas (order 0) and its panels.
        float panelMetres = Vector3.Dot(near.parent.position - eye.position, eye.forward);
        depthPlane.sortingOrder = metres < panelMetres ? 1 : -1;
        view.MoveTo(plane, metres);
    }

    private void RestartSegment()
    {
        indexField.SetValue(cam, segmentStartStep);
        lastIndex = segmentStartStep;
        model.Begin(Variants[current]);
        rotationValid = false;
    }

    // The values end with Play, so each change also goes to the Console.
    private void Announce()
    {
        string text = Describe();
        ShowLabel(text, LabelSeconds);
        Debug.Log("MotionCueDebug: " + text);
    }

    private string Describe()
    {
        string text = Titles[current] + TuningNames[tuning] + "\n";
        // The room-fixed stars are always on and do not move with the cue, so neither the threshold nor k applies.
        if (MotionCueModel.RuleOf(Variants[current]) != MotionCueModel.Rule.StarsRoom)
        {
            if (Variants[current] == MotionCueVariant.C3) { text += "operator "; }
            text += "threshold " + thresholdDeg[current].ToString("0.#") + " deg  k " + hopGain[current].ToString("0.##") + "  ";
        }
        if (HasLimit(Variants[current])) { text += "limit " + offsetLimitDeg.ToString("0") + " deg  "; }
        if (MotionCueModel.HasStars(Variants[current]))
        {
            MotionCueVariant variant = Variants[current];
            view.SetStars(variant, starSpacingDeg);
            string spacing = MotionCueView.ClampSpacing(starSpacingDeg).ToString("0.#");
            if (MotionCueView.UsesLatLonGrid(variant))
            {
                int latitude = view.LatitudeDivisions;
                string step = (180f / latitude).ToString("0.##");
                text += "grid " + view.StarTotal + ", lat " + latitude + " / lon " + (2 * latitude) +
                    " (target " + spacing + " deg, step " + step + " deg)\n";
            }
            else
            {
                text += "Poisson " + view.StarTotal + " (min " + spacing + " deg)  ";
            }
        }
        return text + "depth " + DepthMetres[depthLevel].ToString("0.0") + " m  centre " + centreDeg.ToString("0") +
            " deg  size " + (sizeScale * 100f).ToString("0") + "%";
    }

    private void ShowLabel(string text, float seconds)
    {
        labelText.text = text;
        label.SetActive(true);
        labelUntil = Time.time + seconds;
    }

    // Head-locked and shown briefly, so it does not act as a lasting reference in the view.
    private void BuildLabel()
    {
        int layer = LayerMask.NameToLayer("UI");
        label = new GameObject("MotionCueDebugLabel", typeof(RectTransform));
        label.layer = layer;
        label.transform.SetParent(GameObject.FindWithTag("MainCamera").transform, false);
        var canvas = label.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.WorldSpace;
        canvas.sortingOrder = 100;
        var rect = (RectTransform)label.transform;
        rect.sizeDelta = new Vector2(760f, 300f);
        rect.localPosition = new Vector3(0f, 0.21f, 0.8f);
        rect.localScale = Vector3.one * 0.001f;
        label.AddComponent<Image>().color = new Color(0f, 0f, 0f, 0.7f);
        var text = new GameObject("Text", typeof(RectTransform));
        text.layer = layer;
        text.transform.SetParent(label.transform, false);
        var textRect = (RectTransform)text.transform;
        textRect.anchorMin = Vector2.zero;
        textRect.anchorMax = Vector2.one;
        textRect.offsetMin = Vector2.zero;
        textRect.offsetMax = Vector2.zero;
        labelText = text.AddComponent<TextMeshProUGUI>();
        labelText.fontSize = 36f;
        labelText.alignment = TextAlignmentOptions.Center;
        labelText.color = Color.white;
        label.SetActive(false);
    }

    private static Canvas NewDepthPlane(Transform eye, int layer)
    {
        var plane = new GameObject("MotionCueDepthPlane", typeof(RectTransform));
        plane.layer = layer;
        plane.transform.SetParent(eye, false);
        var canvas = plane.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.WorldSpace;
        return canvas;
    }
}

// The operator's view changes once per replay step (12 to 15 a second), the participant's every rendered frame, so a
// cue fed the steps as they come jumps when the operator turns and glides when the participant does. Each step is laid
// out evenly over the frames up to the next one, timed by the steps' own arrivals, and what is left passes on to the
// next. Nothing is predicted, so the cue never runs past the operator, and live data works the same.
public sealed class OperatorPacer
{
    private const float IntervalWeight = 0.2f;
    private Quaternion shown, received, pending;   // pending: the turn still to show, in the view's own frame
    private float interval, sinceStep, rate;

    public void Reset(Quaternion op)
    {
        shown = received = op;
        pending = Quaternion.identity;
        interval = sinceStep = rate = 0f;
    }

    // The operator's view to use this frame; arrived: a step came in this frame and op is its view.
    public Quaternion Advance(Quaternion op, bool arrived, float dt)
    {
        sinceStep += dt;
        if (arrived)
        {
            interval = interval > 0f ? Mathf.Lerp(interval, sinceStep, IntervalWeight) : sinceStep;
            sinceStep = 0f;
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

// The rules of one cue, without drawing, run once per rendered frame. Offsets are degrees, x right and y up, in the
// direction the dots move, which is against the picture's flow. Every rule but the room-fixed stars' moves by gain
// times the relative view change, only from a trigger until the hold runs out, and without smoothing; StarsSeparate
// does so with the operator's own turn instead.
public sealed class MotionCueModel
{
    public enum Rule { Turn, Line, StarsRoom, StarsFlow, StarsSeparate }

    // A cue comes on while the rotation within the last WindowSeconds reaches the threshold and goes off HoldSeconds
    // after it falls below. The window spans at least two picture updates at 12 to 15 FPS, so replay and live data
    // need no separate handling.
    public const float WindowSeconds = 0.2f, HoldSeconds = 0.3f;
    private const float TipShare = 0.8f;

    public MotionCueVariant Variant { get; private set; }
    public Rule CueRule { get; private set; }
    public bool Shown { get; private set; }
    public Vector2 Offset { get; private set; }   // dot offset or line tip
    public float ReachDeg { get; private set; }   // how far Offset may go
    // The star sphere's turn: in view coordinates for StarsFlow, in the star anchor's for StarsSeparate.
    public Quaternion StarTurn { get; private set; }

    private readonly Queue<KeyValuePair<float, Vector3>> recent = new Queue<KeyValuePair<float, Vector3>>();
    private float time, lastAbove;

    public static Rule RuleOf(MotionCueVariant variant)
    {
        switch (variant)
        {
            case MotionCueVariant.A1: return Rule.Turn;
            case MotionCueVariant.A2: return Rule.Line;
            case MotionCueVariant.B1: case MotionCueVariant.C1: return Rule.StarsRoom;
            case MotionCueVariant.C3: return Rule.StarsSeparate;
            default: return Rule.StarsFlow;
        }
    }

    public static bool HasStars(MotionCueVariant variant)
    {
        Rule rule = RuleOf(variant);
        return rule == Rule.StarsRoom || rule == Rule.StarsFlow || rule == Rule.StarsSeparate;
    }

    // Relative view change between two samples as a vector: its length is the angle between the two view
    // changes in degrees, its direction the canvas direction, combined as in VRHostCameraControl.ChangetheDotPosition.
    public static Vector2 RelativeStep(Quaternion prevOp, Quaternion op, Quaternion prevPart, Quaternion part)
    {
        Quaternion partDelta = Quaternion.Inverse(prevPart) * part;
        Quaternion opDelta = Quaternion.Inverse(prevOp) * op;
        float angleDeg = Vector3.Angle(partDelta * Vector3.forward, opDelta * Vector3.forward);
        Vector3 f = Quaternion.Inverse(partDelta) * opDelta * Vector3.forward;
        f.z = 0;
        f.Normalize();
        return new Vector2(f.x, f.y) * angleDeg;
    }

    // The operator's turn between two world rotations as a rotation vector in degrees, about axes fixed to anchor (the
    // star anchor), so neither the gating nor the accumulated turn changes when the participant turns.
    public static Vector3 OperatorStep(Quaternion previous, Quaternion current, Quaternion anchor)
    {
        Quaternion q = Quaternion.Normalize(Quaternion.Inverse(anchor) * current * Quaternion.Inverse(previous) * anchor);
        Vector3 axis = new Vector3(q.x, q.y, q.z) * (q.w < 0f ? -1f : 1f);
        float length = axis.magnitude;
        if (length == 0f) { return Vector3.zero; }
        return axis * (2f * Mathf.Atan2(length, Mathf.Abs(q.w)) * Mathf.Rad2Deg / length);
    }

    public void Begin(MotionCueVariant variant)
    {
        Variant = variant;
        CueRule = RuleOf(variant);
        Shown = HasStars(variant);
        Offset = Vector2.zero;
        StarTurn = Quaternion.identity;
        recent.Clear();
        time = 0f;
        lastAbove = -HoldSeconds;
    }

    // u: relative view change since the last frame. operatorStep: the operator's own turn since then (OperatorStep),
    // which stands in for u in StarsSeparate; the participant's head turns those stars through the view, below the
    // threshold too. thresholdDeg: the rotation within the last WindowSeconds that brings the cue on. gain: cue
    // movement / rotation. limitDeg: how far A1's dots go from home before they stop; A2's line tips stop at TipShare
    // of it. The window adds up the frames' changes, which stands for the net rotation as the angles are small.
    public void Frame(float dt, Vector2 u, Vector3 operatorStep, float thresholdDeg, float gain, float limitDeg)
    {
        time += dt;
        Vector3 step = CueRule == Rule.StarsSeparate ? operatorStep : new Vector3(u.x, u.y, 0f);
        recent.Enqueue(new KeyValuePair<float, Vector3>(time, step));
        while (recent.Peek().Key <= time - WindowSeconds) { recent.Dequeue(); }
        Vector3 window = Vector3.zero;
        foreach (KeyValuePair<float, Vector3> change in recent) { window += change.Value; }
        float turned = window.magnitude;
        bool above = turned > 0f && turned >= thresholdDeg;
        if (above) { lastAbove = time; }
        bool held = time - lastAbove < HoldSeconds;

        switch (CueRule)
        {
            case Rule.Turn:
                ShowWhileHeld(above, held);
                ReachDeg = limitDeg;
                if (Shown) { Offset = Vector2.ClampMagnitude(Offset + u * gain, ReachDeg); }
                break;
            case Rule.Line:
                ShowWhileHeld(above, held);
                ReachDeg = limitDeg * TipShare;
                if (Shown) { Offset = Vector2.ClampMagnitude(Offset + u * gain, ReachDeg); }
                break;
            case Rule.StarsFlow:
                if (held) { StarTurn = Quaternion.Normalize(Toward(u * gain) * StarTurn); }
                break;
            case Rule.StarsSeparate:
                float angle = operatorStep.magnitude;
                if (held && angle > 0f)
                {
                    StarTurn = Quaternion.Normalize(Quaternion.AngleAxis(angle * gain, operatorStep / angle) * StarTurn);
                }
                break;
        }
    }

    // Turns the view centre by move's length in degrees towards its canvas direction, so stars near the centre move
    // as the dots of the other cues would.
    private static Quaternion Toward(Vector2 move)
    {
        float deg = move.magnitude;
        if (deg <= 0f) { return Quaternion.identity; }
        float rad = deg * Mathf.Deg2Rad, side = Mathf.Sin(rad) / deg;
        return Quaternion.FromToRotation(Vector3.forward, new Vector3(move.x * side, move.y * side, Mathf.Cos(rad)));
    }

    // A1's dots and A2's lines: on at the threshold, starting from home; off once the hold runs out.
    private void ShowWhileHeld(bool above, bool held)
    {
        if (above && !Shown)
        {
            Shown = true;
            Offset = Vector2.zero;
        }
        else if (Shown && !held)
        {
            Offset = Vector2.zero;
            Shown = false;
        }
    }

    // Grow from zero at the clear centre's edge to full size bandDeg beyond it.
    public static float EdgeScale(float fromEdgeDeg, float bandDeg)
    {
        float x = 1f - Mathf.Clamp01(fromEdgeDeg / bandDeg);
        return 1f - x * x;
    }
}

// Draws a MotionCueModel on the dot plane (Image_Mask1, or a scaled copy of it, see MoveTo) in canvas units. The images
// are created once and reused.
public sealed class MotionCueView
{
    private const float PlaneZ = -2f, DotSize = 10f, LineWidth = 1.8f;
    private const float SmallestDot = 0.03f;
    // Every layout covers the whole sphere, turned against the head for the room-fixed stars and by the cue for the
    // moving ones, so no turn ever reaches an edge. No star inside the clear circle, the centre diameter as both eyes
    // see it together; stars grow from nothing at its edge to full size StarFadeDeg further out. StarsPrepared images
    // are made up front, more than any Poisson layout draws (about 290 at the least spacing); a grid adds what it needs.
    private const int StarsPrepared = 400, StarProbes = 100000;
    private const uint StarSeed = 7u;
    private const float LeastSpacingDeg = 6f, MostSpacingDeg = 20f;
    private const float StarSize = 6f, StarFadeDeg = 5f, StarOuterDeg = 75f;
    private const float EyeOffsetMetres = 0.032f;   // half of a 64 mm interpupillary distance
    private static readonly float CosOuter = Mathf.Cos(StarOuterDeg * Mathf.Deg2Rad);
    // Lines behind dots and stars.
    private readonly Image[] lines = new Image[8], dots = new Image[8];
    private readonly List<Image> stars = new List<Image>(StarsPrepared);
    private readonly Vector2[] octagon = new Vector2[8];   // unit vectors
    private int linesUsed, dotsUsed, starsUsed;
    private float planeShift, clearTan;   // each eye's sideways offset seen on the plane, and the clear radius, in tan
    private float poissonSpacing, sizeScale = 1f;
    private Vector3[] poissonField, latLonField, starField;
    public int LatitudeDivisions { get; private set; }

    public static float ClampSpacing(float deg)
    {
        return Mathf.Clamp(deg, LeastSpacingDeg, MostSpacingDeg);
    }

    public static bool UsesLatLonGrid(MotionCueVariant variant)
    {
        return variant == MotionCueVariant.C1 || variant == MotionCueVariant.C2 || variant == MotionCueVariant.C3;
    }

    public void SetStars(MotionCueVariant variant, float spacingDeg)
    {
        if (!MotionCueModel.HasStars(variant)) { return; }
        float spacing = ClampSpacing(spacingDeg);
        if (UsesLatLonGrid(variant))
        {
            int latitudeDivisions = Mathf.RoundToInt(180f / spacing);
            if (latitudeDivisions != LatitudeDivisions)
            {
                LatitudeDivisions = latitudeDivisions;
                latLonField = BuildLatLonGrid(latitudeDivisions);
            }
            starField = latLonField;
        }
        else
        {
            if (spacing != poissonSpacing)
            {
                poissonSpacing = spacing;
                poissonField = PoissonStars(spacing);
            }
            starField = poissonField;
        }
    }

    public int StarTotal { get { return starField.Length; } }

    public float SizeScale { set { sizeScale = value; } }

    public MotionCueView(Transform plane, Image dotPrefab)
    {
        for (int i = 0; i < lines.Length; i++) { lines[i] = NewImage(plane, "CueLine", Color.white); }
        for (int i = 0; i < dots.Length; i++)
        {
            dots[i] = Object.Instantiate(dotPrefab);
            dots[i].transform.SetParent(plane, false);
            dots[i].enabled = false;
        }
        for (int i = 0; i < StarsPrepared; i++) { AddStar(dotPrefab, plane); }
        for (int i = 0; i < octagon.Length; i++)
        {
            float a = i * 45f * Mathf.Deg2Rad;
            octagon[i] = new Vector2(Mathf.Cos(a), Mathf.Sin(a));
        }
    }

    private void AddStar(Image prefab, Transform plane)
    {
        Image star = Object.Instantiate(prefab);
        star.transform.SetParent(plane, false);
        star.enabled = false;
        stars.Add(star);
    }

    public void Hide()
    {
        linesUsed = dotsUsed = starsUsed = 0;
        HideUnused();
    }

    // Each eye sees the plane from EyeOffsetMetres to the side, which on a plane d away shifts what it sees by
    // EyeOffsetMetres / d in tan; PutStar keeps the stars out of the clear circle for both eyes.
    public void MoveTo(Transform plane, float metres)
    {
        foreach (Image[] group in new[] { lines, dots })
        {
            foreach (Image image in group) { image.transform.SetParent(plane, false); }
        }
        foreach (Image star in stars) { star.transform.SetParent(plane, false); }
        planeShift = EyeOffsetMetres / metres;
    }

    // headTurn: the participant's head rotation since the room-fixed stars were placed. centreDeg: the diameter of the
    // cue-free centre, see Place.
    public void Draw(MotionCueModel cue, float unitsPerTan, Quaternion headTurn, float centreDeg)
    {
        linesUsed = dotsUsed = starsUsed = 0;
        if (unitsPerTan > 0f) { Place(cue, unitsPerTan, unitsPerTan * Mathf.Deg2Rad, headTurn, centreDeg); }
        HideUnused();
    }

    // Maximal Poisson-disk sampling on the sphere, dart throwing as in Cline et al. 2009 (docs/star-layout.md): each
    // star is drawn uniformly from the directions not yet within the spacing of a star, tracked on StarProbes random
    // directions, until none is left. So no two stars are closer than the spacing and no gap is wider, to within a
    // fraction of a degree. The generator is xorshift32 with a fixed seed, so the layout does not depend on
    // System.Random's implementation.
    private static Vector3[] PoissonStars(float spacingDeg)
    {
        uint state = StarSeed;
        var free = new Vector3[StarProbes];
        for (int i = 0; i < free.Length; i++) { free[i] = RandomDirection(ref state); }
        int left = free.Length;
        float cosSpacing = Mathf.Cos(spacingDeg * Mathf.Deg2Rad);
        var result = new List<Vector3>();
        while (left > 0)
        {
            Vector3 star = free[(int)(NextFloat(ref state) * left)];
            result.Add(star);
            int kept = 0;
            for (int i = 0; i < left; i++)
            {
                if (Vector3.Dot(free[i], star) < cosSpacing) { free[kept++] = free[i]; }
            }
            left = kept;
        }
        return result.ToArray();
    }

    // Keep meridians aligned even near the poles. Both axes use the same angular step.
    private static Vector3[] BuildLatLonGrid(int latitudeDivisions)
    {
        int longitudeDivisions = 2 * latitudeDivisions;
        var points = new Vector3[2 + (latitudeDivisions - 1) * longitudeDivisions];
        points[0] = Vector3.up;
        int index = 1;
        float step = Mathf.PI / latitudeDivisions;
        for (int latitude = 1; latitude < latitudeDivisions; latitude++)
        {
            float polar = latitude * step;
            float radius = Mathf.Sin(polar);
            float height = Mathf.Cos(polar);
            for (int longitude = 0; longitude < longitudeDivisions; longitude++)
            {
                float azimuth = longitude * step;
                points[index++] = new Vector3(radius * Mathf.Sin(azimuth), height, radius * Mathf.Cos(azimuth));
            }
        }
        points[index] = Vector3.down;
        return points;
    }

    // Uniform over the sphere: height uniform in [-1, 1], azimuth uniform.
    private static Vector3 RandomDirection(ref uint state)
    {
        float y = 2f * NextFloat(ref state) - 1f, a = 2f * Mathf.PI * NextFloat(ref state), r = Mathf.Sqrt(1f - y * y);
        return new Vector3(r * Mathf.Sin(a), y, r * Mathf.Cos(a));
    }

    private static float NextFloat(ref uint state)
    {
        state ^= state << 13;
        state ^= state >> 17;
        state ^= state << 5;
        return (state >> 8) * (1f / 16777216f);
    }

    // The cue-free centre is a circle of centreDeg that no mark enters: the dots and lines start their reach
    // (MotionCueModel.ReachDeg) outside it, and the stars stay out of it for both eyes (PutStar).
    private void Place(MotionCueModel cue, float unitsPerTan, float unitsPerDeg, Quaternion headTurn, float centreDeg)
    {
        float halfTan = Mathf.Tan(centreDeg * 0.5f * Mathf.Deg2Rad);
        Vector2[] home = octagon;
        float homeScale = (halfTan + cue.ReachDeg * Mathf.Deg2Rad) * unitsPerTan;
        Vector2 tip = cue.Offset * unitsPerDeg;
        float dotSize = DotSize * sizeScale;
        clearTan = halfTan;
        switch (cue.CueRule)
        {
            case MotionCueModel.Rule.Turn:
                if (cue.Shown) { foreach (Vector2 h in home) { PutDot(h * homeScale + tip, dotSize); } }
                break;
            case MotionCueModel.Rule.Line:
                foreach (Vector2 h in home)
                {
                    if (cue.Shown) { PutLine(lines[linesUsed++], h * homeScale, h * homeScale + tip, LineWidth * sizeScale); }
                    PutDot(h * homeScale, dotSize);
                }
                break;
            case MotionCueModel.Rule.StarsRoom:
                if (cue.Shown) { PutStars(Quaternion.Inverse(headTurn), unitsPerTan); }
                break;
            case MotionCueModel.Rule.StarsFlow:
                if (cue.Shown) { PutStars(cue.StarTurn, unitsPerTan); }
                break;
            case MotionCueModel.Rule.StarsSeparate:
                if (cue.Shown) { PutStars(Quaternion.Inverse(headTurn) * cue.StarTurn, unitsPerTan); }
                break;
        }
    }

    private void PutDot(Vector2 position, float size)
    {
        Image dot = dots[dotsUsed++];
        dot.rectTransform.localPosition = new Vector3(position.x, position.y, PlaneZ);
        dot.rectTransform.sizeDelta = new Vector2(size, size);
        dot.enabled = true;
    }

    // turn: the star sphere's rotation into view coordinates.
    private void PutStars(Quaternion turn, float unitsPerTan)
    {
        foreach (Vector3 s in starField)
        {
            Vector3 d = turn * s;   // a unit vector, so d.z is the cosine of its angle from the view centre
            if (d.z >= CosOuter) { PutStar(new Vector2(d.x, d.y) / d.z, unitsPerTan); }
        }
    }

    // tan: the star's place on the plane in tan(angle). The eye that sees it nearer the centre decides: no star where
    // that eye would see it inside the clear circle, and with a fade its size follows EdgeScale of how many degrees
    // beyond the circle that eye sees it.
    private void PutStar(Vector2 tan, float unitsPerTan)
    {
        float seen = new Vector2(Mathf.Abs(Mathf.Abs(tan.x) - planeShift), tan.y).magnitude;
        float beyondDeg = (Mathf.Atan(seen) - Mathf.Atan(clearTan)) * Mathf.Rad2Deg;
        if (beyondDeg <= 0f) { return; }
        float scale = MotionCueModel.EdgeScale(beyondDeg, StarFadeDeg);
        if (scale <= SmallestDot) { return; }
        if (starsUsed == stars.Count) { AddStar(stars[0], stars[0].transform.parent); }
        Image star = stars[starsUsed++];
        star.rectTransform.localPosition = new Vector3(tan.x * unitsPerTan, tan.y * unitsPerTan, PlaneZ);
        star.rectTransform.sizeDelta = Vector2.one * (StarSize * scale * sizeScale);
        star.enabled = true;
    }

    private static void PutLine(Image line, Vector2 from, Vector2 to, float width)
    {
        Vector2 d = to - from;
        Vector2 middle = (from + to) * 0.5f;
        line.rectTransform.localPosition = new Vector3(middle.x, middle.y, PlaneZ);
        line.rectTransform.localRotation = Quaternion.Euler(0f, 0f, Mathf.Atan2(d.y, d.x) * Mathf.Rad2Deg);
        line.rectTransform.sizeDelta = new Vector2(d.magnitude, width);
        line.enabled = true;
    }

    private void HideUnused()
    {
        for (int i = linesUsed; i < lines.Length; i++) { lines[i].enabled = false; }
        for (int i = dotsUsed; i < dots.Length; i++) { dots[i].enabled = false; }
        for (int i = starsUsed; i < stars.Count; i++) { stars[i].enabled = false; }
    }

    private static Image NewImage(Transform plane, string name, Color color)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        go.layer = plane.gameObject.layer;
        go.transform.SetParent(plane, false);
        var image = go.GetComponent<Image>();
        image.color = color;
        image.raycastTarget = false;
        image.enabled = false;
        return image;
    }
}
#endif
