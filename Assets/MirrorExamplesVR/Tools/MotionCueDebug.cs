#if UNITY_EDITOR || DEVELOPMENT_BUILD
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.XR;

// Variants compared by MotionCueDebug, numbered as chosen: A1 PointOnly's rectangle of dots, here under the shared
// rule, A2 moving dots on an octagon, B1 white lines from the same dots, B2 windows the dot enters from the edge, C1 a
// star field fixed in the room, C2 a star field moved by the relative motion, their stars growing from nothing at the
// edge of the clear centre. D1/D2 use a spherical triangle lattice and D3/D4 a latitude-longitude grid.
public enum MotionCueVariant { A1, A2, B1, B2, C1, C2, D1, D2, D3, D4 }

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
    public float[] thresholdDeg = { 2f, 2f, 2f, 2f, 2f, 2f, 2f, 2f, 2f, 2f };
    public float[] hopGain = { 0.6f, 0.6f, 0.6f, 0.6f, 0.6f, 0.6f, 0.6f, 0.6f, 0.6f, 0.6f };
    public int depthLevel = 2;   // index into DepthMetres
    public float centreDeg = 45f;   // diameter of the cue-free centre, see MotionCueView.Place
    public float offsetLimitDeg = 15f;   // see MotionCueModel.Frame
    public float sizeScale = 1f;   // dots, lines, B2's ring strokes and stars
    public float starSpacingDeg = 10f;   // minimum spacing for C, target spacing for D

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
        "A1 dots rectangle", "A2 dots octagon", "B1 lines octagon", "B2 windows from edge", "C1 stars in the room",
        "C2 stars with motion", "D1 stars in the room", "D2 stars with motion",
        "D3 lat/lon grid in the room", "D4 lat/lon grid with motion" };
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
        // The room-fixed stars take the view at this first frame as their frame and stay in the room from here on; the
        // segment's own restarts keep them in place.
        starAnchor = cam.subcamera.transform.rotation;
        ShowLabel(Describe(), LabelSeconds);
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
        if (index < segmentStartStep || index >= end) { RestartSegment(); }
        else
        {
            Quaternion op = (Quaternion)rotationField.GetValue(cam), part = cam.subcamera.transform.rotation;
            bool arrived = index != lastIndex;
            if (rotationValid)
            {
                Quaternion shown = pacer.Advance(op, arrived, Time.deltaTime);
                u = MotionCueModel.RelativeStep(prevOp, shown, prevPart, part);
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
        model.Frame(Time.deltaTime, u, thresholdDeg[current], hopGain[current], offsetLimitDeg);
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
        starAnchor = cam.subcamera.transform.rotation;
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
                text += MotionCueView.UsesLattice(variant)
                    ? "lattice " + view.StarTotal + ", f " + view.Subdivision + " (target " + spacing + " deg)  "
                    : "Poisson " + view.StarTotal + " (min " + spacing + " deg)  ";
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
// times the relative view change, only from a trigger until the hold runs out, and without smoothing.
public sealed class MotionCueModel
{
    public enum Rule { Turn, Line, WindowFromEdge, StarsRoom, StarsFlow }

    // A cue comes on while the relative rotation within the last WindowSeconds reaches the threshold and goes off
    // HoldSeconds after it falls below. The window spans at least two picture updates at 12 to 15 FPS, so replay and
    // live data need no separate handling.
    public const float WindowSeconds = 0.2f, HoldSeconds = 0.3f;
    public const float WindowRadiusDeg = 9f;
    private const float TipShare = 0.8f;
    private const float ShrinkSeconds = 0.15f, SpeedForDirection = 1f;

    public MotionCueVariant Variant { get; private set; }
    public Rule CueRule { get; private set; }
    public bool Shown { get; private set; }
    public Vector2 Offset { get; private set; }         // dot offset or line tip
    public float ReachDeg { get; private set; }         // how far Offset may go
    public Vector2 WindowOffset { get; private set; }   // shared content of the windows
    public float WindowScale { get; private set; }
    public Quaternion StarTurn { get; private set; }    // the moving star sphere, turned in view coordinates

    private readonly Queue<KeyValuePair<float, Vector2>> recent = new Queue<KeyValuePair<float, Vector2>>();
    private float time, lastAbove, shrinkLeft;
    private Vector2 direction;

    public static Rule RuleOf(MotionCueVariant variant)
    {
        switch (variant)
        {
            case MotionCueVariant.A1: case MotionCueVariant.A2: return Rule.Turn;
            case MotionCueVariant.B1: return Rule.Line;
            case MotionCueVariant.B2: return Rule.WindowFromEdge;
            case MotionCueVariant.C1:
            case MotionCueVariant.D1:
            case MotionCueVariant.D3: return Rule.StarsRoom;
            default: return Rule.StarsFlow;
        }
    }

    public static bool HasStars(MotionCueVariant variant)
    {
        Rule rule = RuleOf(variant);
        return rule == Rule.StarsRoom || rule == Rule.StarsFlow;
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

    public void Begin(MotionCueVariant variant)
    {
        Variant = variant;
        CueRule = RuleOf(variant);
        Shown = IsStars;
        Offset = WindowOffset = Vector2.zero;
        WindowScale = 1f;
        StarTurn = Quaternion.identity;
        recent.Clear();
        time = shrinkLeft = 0f;
        lastAbove = -HoldSeconds;
        direction = Vector2.right;
    }

    // u: relative view change since the last frame. thresholdDeg: the relative rotation within the last WindowSeconds
    // that brings the cue on. gain: dot movement / u. limitDeg: how far A1's and A2's dots go from home before they
    // stop; B1's line tips stop at TipShare of it. The window adds up the frames' changes, which stands for the net
    // rotation as the angles are small.
    public void Frame(float dt, Vector2 u, float thresholdDeg, float gain, float limitDeg)
    {
        time += dt;
        recent.Enqueue(new KeyValuePair<float, Vector2>(time, u));
        while (recent.Peek().Key <= time - WindowSeconds) { recent.Dequeue(); }
        Vector2 window = Vector2.zero;
        foreach (KeyValuePair<float, Vector2> change in recent) { window += change.Value; }
        float turned = window.magnitude, speed = turned / WindowSeconds;
        if (speed > SpeedForDirection) { direction = window / turned; }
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
            case Rule.WindowFromEdge:
                if (above && !Shown)
                {
                    Shown = true;
                    WindowScale = 1f;
                    WindowOffset = direction * (-WindowRadiusDeg * 0.999f);
                }
                if (Shown && shrinkLeft <= 0f)
                {
                    MoveWindowDot(u * gain);
                    if (!held) { shrinkLeft = ShrinkSeconds; }
                }
                if (shrinkLeft > 0f) { Shrink(dt); }
                break;
            default:
                // The stars stay on; C2's move only while held, as the other cues do.
                if (CueRule == Rule.StarsFlow && held) { StarTurn = Quaternion.Normalize(Toward(u * gain) * StarTurn); }
                break;
        }
    }

    private bool IsStars { get { return HasStars(Variant); } }

    // Turns the view centre by move's length in degrees towards its canvas direction, so stars near the centre move
    // as the dots of the other cues would.
    private static Quaternion Toward(Vector2 move)
    {
        float deg = move.magnitude;
        if (deg <= 0f) { return Quaternion.identity; }
        float rad = deg * Mathf.Deg2Rad, side = Mathf.Sin(rad) / deg;
        return Quaternion.FromToRotation(Vector3.forward, new Vector3(move.x * side, move.y * side, Mathf.Cos(rad)));
    }

    // A1, A2 and B1's lines: on at the threshold, starting from home; off once the hold runs out.
    private void ShowWhileHeld(bool above, bool held)
    {
        if (above && !Shown)
        {
            Shown = true;
            Offset = Vector2.zero;
        }
        else if (Shown && !held) { Clear(); }
    }

    // Dot size inside a window, 1 at the centre and 0 at the edge, so a dot changes sides only at size zero.
    public float WindowDotScale()
    {
        return EdgeScale(WindowRadiusDeg - WindowOffset.magnitude, WindowRadiusDeg) * WindowScale;
    }

    // B2's dot size near the window edge, which D's stars use too: 0 at the edge and 1 from bandDeg inside it on, as
    // 1 - (1 - x)².
    public static float EdgeScale(float fromEdgeDeg, float bandDeg)
    {
        float x = 1f - Mathf.Clamp01(fromEdgeDeg / bandDeg);
        return 1f - x * x;
    }

    private void Clear()
    {
        Offset = Vector2.zero;
        Shown = false;
    }

    private void MoveWindowDot(Vector2 move)
    {
        WindowOffset += move;
        if (WindowOffset.magnitude < WindowRadiusDeg) { return; }
        // Cross to the other end of the same chord, where the dot is as small as where it left.
        float length = move.magnitude;
        Vector2 along = length > 0f ? move / length : Vector2.zero;
        float k = Vector2.Dot(WindowOffset, along);
        Vector2 crossed = k > 0f ? WindowOffset - 2f * k * along : WindowOffset;
        float radius = crossed.magnitude;
        if (radius > 0f) { WindowOffset = crossed * (Mathf.Min(radius, WindowRadiusDeg * 0.999f) / radius); }
    }

    private void Shrink(float dt)
    {
        shrinkLeft -= dt;
        WindowScale = Mathf.Max(0f, shrinkLeft / ShrinkSeconds);
        if (shrinkLeft > 0f) { return; }
        shrinkLeft = 0f;
        WindowOffset = Vector2.zero;
        WindowScale = 1f;
        Shown = false;
    }
}

// Draws a MotionCueModel on the dot plane (Image_Mask1, or a scaled copy of it, see MoveTo) in canvas units. The images
// are created once and reused.
public sealed class MotionCueView
{
    private const float PlaneZ = -2f, DotSize = 10f, WindowDotSize = 14f, LineWidth = 1.8f;
    private const float SmallestDot = 0.03f, RingAlpha = 0.4f;
    // All layouts cover the whole sphere, turned against the head for the room-fixed stars and by the cue for the
    // moving ones, so no turn ever reaches an edge. No star inside the clear circle, the centre
    // diameter as both eyes see it together; stars grow from nothing at its edge to full size StarFadeDeg further out.
    private const int PoissonDrawLimit = 400, StarProbes = 100000;
    private const uint StarSeed = 7u;
    private const float LeastSpacingDeg = 6f, MostSpacingDeg = 20f;
    private const float StarSize = 6f, StarFadeDeg = 5f, StarOuterDeg = 75f;
    private const float EyeOffsetMetres = 0.032f;   // half of a 64 mm interpupillary distance
    private static readonly float CosOuter = Mathf.Cos(StarOuterDeg * Mathf.Deg2Rad);
    // An equal-area triangular grid has area sqrt(3)/2 times step squared per vertex. Approximate the sphere by 10f².
    private static readonly float LatticeStep = Mathf.Sqrt(4f * Mathf.PI / (5f * Mathf.Sqrt(3f))) * Mathf.Rad2Deg;
    private const int RingTexture = 256;
    private const float RingHalfWidth = 1.4f, RingRadius = RingTexture / 2f - 3f;   // texture pixels
    private static readonly Vector2[] Rectangle = {   // A1: PointOnly's layout
        new Vector2(-120f, -75f), new Vector2(120f, -75f), new Vector2(-120f, 75f), new Vector2(120f, 75f),
        new Vector2(-120f, 0f), new Vector2(120f, 0f), new Vector2(0f, -75f), new Vector2(0f, 75f) };
    private static readonly Vector2[] Corners = { new Vector2(1f, 1f), new Vector2(-1f, 1f), new Vector2(-1f, -1f), new Vector2(1f, -1f) };

    // Created in drawing order: windows behind, then lines, dots and stars.
    private readonly Image[] rings = new Image[4], lines = new Image[8], dots = new Image[8];
    private readonly List<Image> stars = new List<Image>(PoissonDrawLimit);
    private readonly Vector2[] octagon = new Vector2[8];   // unit vectors
    private int ringsUsed, linesUsed, dotsUsed, starsUsed;
    private float planeShift, clearTan;   // each eye's sideways offset seen on the plane, and the clear radius, in tan
    private float poissonSpacing, sizeScale = 1f;
    private Vector3[] poissonField, latticeField, latLonField, starField;
    public int Subdivision { get; private set; }
    public int LatitudeDivisions { get; private set; }

    public static float ClampSpacing(float deg)
    {
        return Mathf.Clamp(deg, LeastSpacingDeg, MostSpacingDeg);
    }

    public static bool UsesLattice(MotionCueVariant variant)
    {
        return variant == MotionCueVariant.D1 || variant == MotionCueVariant.D2;
    }

    public static bool UsesLatLonGrid(MotionCueVariant variant)
    {
        return variant == MotionCueVariant.D3 || variant == MotionCueVariant.D4;
    }

    public void SetStars(MotionCueVariant variant, float spacingDeg)
    {
        if (!MotionCueModel.HasStars(variant)) { return; }
        float spacing = ClampSpacing(spacingDeg);
        if (UsesLattice(variant))
        {
            int subdivision = LatticeSubdivision(spacing);
            if (subdivision != Subdivision)
            {
                Subdivision = subdivision;
                latticeField = LatticeStars(subdivision);
            }
            starField = latticeField;
        }
        else if (UsesLatLonGrid(variant))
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

    // Scales every mark's size, the ring strokes too, which are drawn into the ring texture again.
    public float SizeScale
    {
        set
        {
            if (value == sizeScale) { return; }
            sizeScale = value;
            Sprite old = rings[0].sprite;
            Sprite ring = RingSprite(RingHalfWidth * sizeScale);
            foreach (Image image in rings) { image.sprite = ring; }
            Object.Destroy(old.texture);
            Object.Destroy(old);
        }
    }

    public MotionCueView(Transform plane, Image dotPrefab)
    {
        Sprite ring = RingSprite(RingHalfWidth);
        for (int i = 0; i < rings.Length; i++)
        {
            rings[i] = NewImage(plane, "CueWindow", new Color(1f, 1f, 1f, RingAlpha));
            rings[i].sprite = ring;
        }
        for (int i = 0; i < lines.Length; i++) { lines[i] = NewImage(plane, "CueLine", Color.white); }
        for (int i = 0; i < dots.Length; i++)
        {
            dots[i] = Object.Instantiate(dotPrefab);
            dots[i].transform.SetParent(plane, false);
            dots[i].enabled = false;
        }
        for (int i = 0; i < PoissonDrawLimit; i++)
        {
            AddStar(dotPrefab, plane);
        }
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
        ringsUsed = linesUsed = dotsUsed = starsUsed = 0;
        HideUnused();
    }

    // Each eye sees the plane from EyeOffsetMetres to the side, which on a plane d away shifts what it sees by
    // EyeOffsetMetres / d in tan; PutStar keeps the stars out of the clear circle for both eyes.
    public void MoveTo(Transform plane, float metres)
    {
        foreach (Image[] group in new[] { rings, lines, dots })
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
        ringsUsed = linesUsed = dotsUsed = starsUsed = 0;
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

    private static int LatticeSubdivision(float targetDeg)
    {
        int f = Mathf.FloorToInt(LatticeStep / targetDeg);
        return LatticeStep / f - targetDeg <= targetDeg - LatticeStep / (f + 1) ? f : f + 1;
    }

    private static Vector3[] LatticeStars(int f)
    {
        float g = (1f + Mathf.Sqrt(5f)) * 0.5f;
        Vector3[] corners = {
            new Vector3(0, 1, g), new Vector3(0, -1, g), new Vector3(0, 1, -g), new Vector3(0, -1, -g),
            new Vector3(g, 0, 1), new Vector3(g, 0, -1), new Vector3(-g, 0, 1), new Vector3(-g, 0, -1),
            new Vector3(1, g, 0), new Vector3(-1, g, 0), new Vector3(1, -g, 0), new Vector3(-1, -g, 0) };
        var result = new List<Vector3>(10 * f * f + 2);
        foreach (Vector3 corner in corners) { result.Add(corner.normalized); }
        // Edges have length 2. Emit each edge and each triangular face's interior once, avoiding duplicates at seams.
        for (int a = 0; a < corners.Length; a++)
        for (int b = a + 1; b < corners.Length; b++)
        {
            Vector3 x = corners[a], y = corners[b];
            if ((x - y).sqrMagnitude > 5f) { continue; }
            for (int i = 1; i < f; i++) { result.Add((x * (f - i) + y * i).normalized); }
            for (int c = b + 1; c < corners.Length; c++)
            {
                Vector3 z = corners[c];
                if ((x - z).sqrMagnitude > 5f || (y - z).sqrMagnitude > 5f) { continue; }
                for (int i = 1; i < f; i++)
                for (int j = 1; j < f - i; j++)
                {
                    result.Add((x * (f - i - j) + y * i + z * j).normalized);
                }
            }
        }
        return result.ToArray();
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

    // The cue-free centre is a circle of centreDeg that no mark enters: A2's dots and B1's lines start their reach
    // (MotionCueModel.ReachDeg) outside it, C's stars stay out of it and B2's windows touch it with their inner edges.
    // A1 keeps PointOnly's layout, as the original method's control, whatever the centre.
    private void Place(MotionCueModel cue, float unitsPerTan, float unitsPerDeg, Quaternion headTurn, float centreDeg)
    {
        float halfTan = Mathf.Tan(centreDeg * 0.5f * Mathf.Deg2Rad);
        Vector2[] home = octagon;
        float homeScale = (halfTan + cue.ReachDeg * Mathf.Deg2Rad) * unitsPerTan;
        if (cue.Variant == MotionCueVariant.A1)
        {
            home = Rectangle;
            homeScale = 1f;
        }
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
                if (cue.Shown) { PutStars(Quaternion.Inverse(headTurn), unitsPerTan, cue.Variant); }
                break;
            case MotionCueModel.Rule.StarsFlow:
                if (cue.Shown) { PutStars(cue.StarTurn, unitsPerTan, cue.Variant); }
                break;
            default:
                // Window centres on the diagonals, MotionCueModel.WindowRadiusDeg beyond the clear circle.
                float windowDeg = centreDeg * 0.5f + MotionCueModel.WindowRadiusDeg;
                float windowCentre = Mathf.Tan(windowDeg * Mathf.Deg2Rad) / Mathf.Sqrt(2f) * unitsPerTan;
                float radius = Mathf.Tan(MotionCueModel.WindowRadiusDeg * Mathf.Deg2Rad) * unitsPerTan;
                float size = cue.WindowDotScale() * sizeScale;
                foreach (Vector2 corner in Corners)
                {
                    PutRing(corner * windowCentre, radius);
                    if (cue.Shown && size > SmallestDot) { PutDot(corner * windowCentre + cue.WindowOffset * unitsPerDeg, WindowDotSize * size); }
                }
                break;
        }
    }

    private void PutRing(Vector2 centre, float radius)
    {
        Image ring = rings[ringsUsed++];
        ring.rectTransform.localPosition = new Vector3(centre.x, centre.y, PlaneZ);
        float size = 2f * radius * (RingTexture / 2f) / RingRadius;
        ring.rectTransform.sizeDelta = new Vector2(size, size);
        ring.enabled = true;
    }

    private void PutDot(Vector2 position, float size)
    {
        Image dot = dots[dotsUsed++];
        dot.rectTransform.localPosition = new Vector3(position.x, position.y, PlaneZ);
        dot.rectTransform.sizeDelta = new Vector2(size, size);
        dot.enabled = true;
    }

    // turn: the star sphere's rotation into view coordinates.
    private void PutStars(Quaternion turn, float unitsPerTan, MotionCueVariant variant)
    {
        bool regular = UsesLattice(variant) || UsesLatLonGrid(variant);
        foreach (Vector3 s in starField)
        {
            Vector3 d = turn * s;   // a unit vector, so d.z is the cosine of its angle from the view centre
            if (d.z >= CosOuter) { PutStar(new Vector2(d.x, d.y) / d.z, unitsPerTan, regular); }
        }
    }

    // tan: the star's place on the plane in tan(angle). The eye that sees it nearer the centre decides: no star where
    // that eye would see it inside the clear circle, and with a fade its size follows EdgeScale of how many degrees
    // beyond the circle that eye sees it.
    private void PutStar(Vector2 tan, float unitsPerTan, bool regular)
    {
        float seen = new Vector2(Mathf.Abs(Mathf.Abs(tan.x) - planeShift), tan.y).magnitude;
        float beyondDeg = (Mathf.Atan(seen) - Mathf.Atan(clearTan)) * Mathf.Rad2Deg;
        if (beyondDeg <= 0f) { return; }
        float scale = MotionCueModel.EdgeScale(beyondDeg, StarFadeDeg);
        if (scale <= SmallestDot || (!regular && starsUsed == PoissonDrawLimit)) { return; }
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
        for (int i = ringsUsed; i < rings.Length; i++) { rings[i].enabled = false; }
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

    private static Sprite RingSprite(float halfWidth)
    {
        var texture = new Texture2D(RingTexture, RingTexture, TextureFormat.RGBA32, false);
        var pixels = new Color32[RingTexture * RingTexture];
        float centre = (RingTexture - 1) / 2f;
        for (int y = 0; y < RingTexture; y++)
        {
            for (int x = 0; x < RingTexture; x++)
            {
                float r = new Vector2(x - centre, y - centre).magnitude;
                float a = Mathf.Clamp01(halfWidth + 0.5f - Mathf.Abs(r - RingRadius));
                pixels[y * RingTexture + x] = new Color32(255, 255, 255, (byte)(a * 255f));
            }
        }
        texture.SetPixels32(pixels);
        texture.Apply();
        return Sprite.Create(texture, new Rect(0f, 0f, RingTexture, RingTexture), new Vector2(0.5f, 0.5f));
    }
}
#endif
