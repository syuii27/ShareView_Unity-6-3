#if UNITY_EDITOR || DEVELOPMENT_BUILD
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.XR;

// Variants compared by MotionCueDebug: A moving dots, B white lines, C trails, each on 1 a rectangle, 2 a circle and
// 3 an ellipse; D windows. Rules, parameters and reasons: docs/motion-cue-designs.md.
public enum MotionCueVariant { A1, A2, A3, B1, B2, B3, C1, C2, C3, D1, D2 }

// Comparison tool for the motion cue variants, kept apart from the experiment flow: it adds itself at Play start, no
// other script knows about it, and it does nothing until the right grip is pressed. Not in release builds.
// Right grip enters and leaves. Inside: A next variant, B previous, index trigger replay the segment. Right stick: up
// and down the gain, left and right the threshold, press to keep the fixed dots of B and C.
public sealed class MotionCueDebug : MonoBehaviour
{
    // Tunable in the Inspector while the tool runs. The arrays hold one value per variant, set with the right stick too;
    // what they mean for each variant: MotionCueModel.Frame.
    public int segmentStartStep = 780, segmentEndStep = 1170;   // recording 1, 60 to 90 s of replay at 13FPS
    public float[] thresholdDeg = { 2f, 2f, 2f, 2f, 2f, 2f, 2f, 2f, 2f, 2f, 2f };
    public float[] hopGain = { 0.6f, 0.6f, 0.6f, 0.6f, 0.6f, 0.6f, 0.2f, 0.2f, 0.2f, 0.6f, 0.6f };

    private const int PointAMaskIndex = 5;
    private const float KeepProjectDotsOff = 1e6f, LabelSeconds = 2.5f, HintSeconds = 7f;
    private const float StickPushed = 0.7f, StickCentred = 0.3f;
    private const float TriggerNotch = 1f, LeastTrigger = 1f, MostTrigger = 8f;
    private const float GainNotch = 0.1f, LeastGain = 0.2f, MostGain = 1f;
    private const float TrailNotch = 0.05f, LeastTrail = 0.05f, MostTrail = 0.4f;
    private const BindingFlags Hidden = BindingFlags.NonPublic | BindingFlags.Instance;
    private static readonly MotionCueVariant[] Variants = (MotionCueVariant[])System.Enum.GetValues(typeof(MotionCueVariant));
    private static readonly string[] Titles = {
        "A1 dots rectangle", "A2 dots circle", "A3 dots ellipse", "B1 line rectangle", "B2 line circle", "B3 line ellipse",
        "C1 trail rectangle", "C2 trail circle", "C3 trail ellipse", "D1 window", "D2 from edge" };

    private readonly MotionCueModel model = new MotionCueModel();
    private MotionCueView view;
    private VRCanvasHUD hud;
    private VRHostCameraControl cam;
    private TMP_Dropdown mask;
    private FieldInfo indexField, playField, rotationField, hudADown, hudBDown;
    private MethodInfo unitsPerTan, trackedPose, replayEnded;
    private GameObject label;
    private TextMeshProUGUI labelText;
    private bool active, entering, gripDown, aDown, bDown, triggerDown, stickPressDown, stickAway, rotationValid;
    private int current, lastIndex, savedMask;
    private float savedThreshold, labelUntil;
    private Quaternion prevOp, prevPart;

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

    public void Replay()
    {
        RestartSegment();
        ShowLabel(Describe(), LabelSeconds);
    }

    // One notch per push: the stick has to come back to the centre before the next one counts.
    public void Stick(Vector2 value)
    {
        float size = value.magnitude;
        if (stickAway) { stickAway = size > StickCentred; return; }
        if (size < StickPushed) { return; }
        stickAway = true;
        if (Mathf.Abs(value.y) >= Mathf.Abs(value.x)) { AdjustGain(value.y > 0f ? 1 : -1); }
        else { AdjustTrigger(value.x > 0f ? 1 : -1); }
    }

    public void AdjustTrigger(int notches)
    {
        thresholdDeg[current] = Mathf.Clamp(thresholdDeg[current] + notches * TriggerNotch, LeastTrigger, MostTrigger);
        Announce();
    }

    public void AdjustGain(int notches)
    {
        bool trail = MotionCueModel.RuleOf(Variants[current]) == MotionCueModel.Rule.Trail;
        float changed = hopGain[current] + notches * (trail ? TrailNotch : GainNotch);
        changed = Mathf.Clamp(changed, trail ? LeastTrail : LeastGain, trail ? MostTrail : MostGain);
        hopGain[current] = Mathf.Round(changed * 100f) / 100f;
        Announce();
    }

    public void ToggleDots()
    {
        if (!HasFixedDots()) { return; }
        view.KeepDots = !view.KeepDots;
        Announce();
    }

    private void Update()
    {
        InputDevice right = InputDevices.GetDeviceAtXRNode(XRNode.RightHand);
        bool grip = Pressed(right, CommonUsages.gripButton, ref gripDown);
        bool a = Pressed(right, CommonUsages.primaryButton, ref aDown);
        bool b = Pressed(right, CommonUsages.secondaryButton, ref bDown);
        bool trigger = Pressed(right, CommonUsages.triggerButton, ref triggerDown);
        bool stickPress = Pressed(right, CommonUsages.primary2DAxisClick, ref stickPressDown);
        if (grip) { Toggle(); }
        if (!active) { return; }
        if (a) { Next(); }
        if (b) { Previous(); }
        if (trigger) { Replay(); }
        if (stickPress) { ToggleDots(); }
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
            if (rotationValid) { u = MotionCueModel.RelativeStep(prevOp, op, prevPart, part); }
            // The first step after a restart moves the view to the segment start, which is no motion.
            if (rotationValid || index != lastIndex)
            {
                prevOp = op;
                prevPart = part;
                rotationValid = true;
            }
            lastIndex = index;
        }
        model.Frame(Time.deltaTime, u, thresholdDeg[current], hopGain[current]);
        view.Draw(model, (float)unitsPerTan.Invoke(cam, null));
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
        savedMask = mask.value;
        savedThreshold = cam.pointAThresholdDegPerSec;
        cam.pointAThresholdDegPerSec = KeepProjectDotsOff;
        mask.value = PointAMaskIndex;
        cam.PlaytheRecord();
        active = true;
        RestartSegment();
        ShowLabel(Describe() + "\nA next  B prev  Trigger replay  Grip exit\nStick k, threshold  Press stick: C dots", HintSeconds);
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
        Replay();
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
        MotionCueModel.Rule rule = MotionCueModel.RuleOf(Variants[current]);
        string text = Titles[current] + "  threshold " + thresholdDeg[current].ToString("0.#") + " deg";
        text += (rule == MotionCueModel.Rule.Trail ? "  length " : "  k ") + hopGain[current].ToString("0.##");
        if (HasFixedDots()) { text += view.KeepDots ? "  dots stay" : "  dots vanish"; }
        return text;
    }

    private bool HasFixedDots()
    {
        MotionCueModel.Rule rule = MotionCueModel.RuleOf(Variants[current]);
        return rule == MotionCueModel.Rule.Line || rule == MotionCueModel.Rule.Trail;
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
        rect.sizeDelta = new Vector2(760f, 160f);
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
}

// The rules of one cue, without drawing, run once per rendered frame. Offsets are degrees, x right and y up, in the
// direction the dots move, which is against the picture's flow.
public sealed class MotionCueModel
{
    public enum Rule { Turn, Line, Trail, Window, WindowFromEdge }
    private enum WindowPhase { None, Shrinking, Regrowing }

    // A cue comes on while the relative rotation within the last WindowSeconds reaches the threshold and goes off
    // HoldSeconds after it falls below. The window spans at least two picture updates at 12 to 15 FPS, so replay and
    // live data need no separate handling.
    public const float WindowSeconds = 0.2f, HoldSeconds = 0.3f;
    public const float WindowCentreDeg = 22f, WindowRadiusDeg = 9f;
    private const float OffsetLimitDeg = 15f, TipLimitDeg = 12f, TrailLimitDeg = 10f;
    private const float SmoothSeconds = 0.04f, ShrinkSeconds = 0.15f, RegrowSeconds = 0.2f;
    private const float QuietSeconds = 0.54f, WindowRestDeg = 0.5f, SpeedForDirection = 1f;

    public MotionCueVariant Variant { get; private set; }
    public Rule CueRule { get; private set; }
    public bool Shown { get; private set; }
    public Vector2 Offset { get; private set; }         // dot offset or line tip
    public Vector2 Smoothed { get; private set; }       // Offset after smoothing over render time
    public Vector2 WindowOffset { get; private set; }   // shared content of the windows
    public float WindowScale { get; private set; }

    private readonly Queue<KeyValuePair<float, Vector2>> recent = new Queue<KeyValuePair<float, Vector2>>();
    private float time, lastAbove, quietTime, phaseLeft;
    private Vector2 direction, pending;
    private WindowPhase phase;

    public static Rule RuleOf(MotionCueVariant variant)
    {
        switch (variant)
        {
            case MotionCueVariant.A1: case MotionCueVariant.A2: case MotionCueVariant.A3: return Rule.Turn;
            case MotionCueVariant.B1: case MotionCueVariant.B2: case MotionCueVariant.B3: return Rule.Line;
            case MotionCueVariant.C1: case MotionCueVariant.C2: case MotionCueVariant.C3: return Rule.Trail;
            case MotionCueVariant.D1: return Rule.Window;
            default: return Rule.WindowFromEdge;
        }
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
        Shown = CueRule == Rule.Window;
        Offset = Smoothed = WindowOffset = pending = Vector2.zero;
        WindowScale = 1f;
        recent.Clear();
        time = quietTime = phaseLeft = 0f;
        lastAbove = -HoldSeconds;
        direction = Vector2.right;
        phase = WindowPhase.None;
    }

    // u: relative view change since the last frame. thresholdDeg: the relative rotation within the last WindowSeconds
    // that brings the cue on; the Window rule's dot follows only above it. gain: dot movement / u; for the Trail rule,
    // line length / speed, in seconds. The window adds up the frames' changes, which stands for the net rotation as
    // the angles are small.
    public void Frame(float dt, Vector2 u, float thresholdDeg, float gain)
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
                if (Shown) { Offset = Vector2.ClampMagnitude(Offset + u * gain, OffsetLimitDeg); }
                break;
            case Rule.Line:
                ShowWhileHeld(above, held);
                if (Shown) { Offset = Vector2.ClampMagnitude(Offset + u * gain, TipLimitDeg); }
                break;
            case Rule.Trail:
                ShowWhileHeld(above, held);
                if (Shown) { Offset = direction * Mathf.Min(TrailLimitDeg, gain * speed); }
                break;
            case Rule.Window:
                if (above && phase == WindowPhase.None) { pending += u * gain; }
                quietTime = above ? 0f : quietTime + dt;
                if (quietTime >= QuietSeconds && phase == WindowPhase.None && WindowOffset.magnitude > WindowRestDeg)
                {
                    phase = WindowPhase.Shrinking;
                    phaseLeft = ShrinkSeconds;
                }
                break;
            case Rule.WindowFromEdge:
                if (above && !Shown)
                {
                    Shown = true;
                    WindowScale = 1f;
                    phase = WindowPhase.None;
                    WindowOffset = direction * (-WindowRadiusDeg * 0.999f);
                    pending = Vector2.zero;
                }
                if (Shown && phase == WindowPhase.None)
                {
                    pending += u * gain;
                    if (!held)
                    {
                        phase = WindowPhase.Shrinking;
                        phaseLeft = ShrinkSeconds;
                    }
                }
                break;
        }
        float blend = 1f - Mathf.Exp(-dt / SmoothSeconds);
        Smoothed += (Offset - Smoothed) * blend;
        if (CueRule == Rule.Window || CueRule == Rule.WindowFromEdge) { AdvanceWindow(dt, blend); }
    }

    // A, B, C: on at the threshold, starting from home; off once the hold runs out.
    private void ShowWhileHeld(bool above, bool held)
    {
        if (above && !Shown)
        {
            Shown = true;
            Offset = Smoothed = Vector2.zero;
        }
        else if (Shown && !held) { Clear(); }
    }

    // Dot size inside a window, 1 at the centre and 0 at the edge, so a dot changes sides only at size zero.
    public float WindowDotScale()
    {
        float rho = WindowOffset.magnitude / WindowRadiusDeg;
        return Mathf.Max(0f, 1f - rho * rho) * WindowScale;
    }

    private void Clear()
    {
        Offset = Smoothed = Vector2.zero;
        Shown = false;
    }

    private void AdvanceWindow(float dt, float blend)
    {
        Vector2 move = pending * blend;
        pending -= move;
        WindowOffset += move;
        if (WindowOffset.magnitude >= WindowRadiusDeg)
        {
            // Cross to the other end of the same chord; the dot has already shrunk to nothing here.
            float length = move.magnitude;
            Vector2 along = length > 0f ? move / length : Vector2.zero;
            float k = Vector2.Dot(WindowOffset, along);
            Vector2 crossed = k > 0f ? WindowOffset - 2f * k * along : WindowOffset;
            float radius = crossed.magnitude;
            if (radius > 0f) { WindowOffset = crossed * (Mathf.Min(radius, WindowRadiusDeg * 0.999f) / radius); }
        }
        if (phase == WindowPhase.Shrinking)
        {
            phaseLeft -= dt;
            WindowScale = Mathf.Max(0f, phaseLeft / ShrinkSeconds);
            if (phaseLeft <= 0f)
            {
                WindowOffset = pending = Vector2.zero;
                if (CueRule == Rule.WindowFromEdge)
                {
                    Shown = false;
                    phase = WindowPhase.None;
                    WindowScale = 1f;
                }
                else
                {
                    phase = WindowPhase.Regrowing;
                    phaseLeft = RegrowSeconds;
                    WindowScale = 0f;
                }
            }
        }
        else if (phase == WindowPhase.Regrowing)
        {
            phaseLeft -= dt;
            WindowScale = 1f - Mathf.Max(0f, phaseLeft / RegrowSeconds);
            if (phaseLeft <= 0f)
            {
                phase = WindowPhase.None;
                WindowScale = 1f;
            }
        }
    }
}

// Draws a MotionCueModel on the dot plane (Image_Mask1) in canvas units. The images are created once and reused.
public sealed class MotionCueView
{
    private const float PlaneZ = -2f, DotSize = 10f, WindowDotSize = 14f, LineWidth = 1.8f;
    // The trail's dark core is as wide as the dot's black centre: 455 of the 1024 px of CircleMaskwithblack.
    private const float CoreSize = DotSize * 455f / 1024f;
    private const float OctagonRadius = 120f, SmallestWindowDot = 0.03f, RingAlpha = 0.4f;
    // The ellipse keeps the circle's horizontal reach and is lower by the headset field's aspect, about 110° by 96° (not
    // an official figure), so its eight dots sit at the same share of the half field.
    private const float EllipseAspect = 1.15f;
    private const int RingTexture = 256;
    private const float RingHalfWidth = 1.4f, RingRadius = RingTexture / 2f - 3f;   // texture pixels
    private static readonly Vector2[] Rectangle = {
        new Vector2(-120f, -75f), new Vector2(120f, -75f), new Vector2(-120f, 75f), new Vector2(120f, 75f),
        new Vector2(-120f, 0f), new Vector2(120f, 0f), new Vector2(0f, -75f), new Vector2(0f, 75f) };
    private static readonly Vector2[] Corners = { new Vector2(1f, 1f), new Vector2(-1f, 1f), new Vector2(-1f, -1f), new Vector2(1f, -1f) };

    // Created in drawing order: windows behind, then lines, dots and the dark core of the trail.
    private readonly Image[] rings = new Image[4], lines = new Image[8], dots = new Image[16], cores = new Image[8];
    private readonly Vector2[] octagon = new Vector2[8], ellipse = new Vector2[8];
    private float ellipseUnits = -1f;
    private int ringsUsed, linesUsed, dotsUsed, coresUsed;

    public bool KeepDots { get; set; }   // B and C: the fixed dots stay when the line is gone

    public MotionCueView(Transform plane, Image dotPrefab)
    {
        Sprite ring = RingSprite();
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
        for (int i = 0; i < cores.Length; i++) { cores[i] = NewImage(plane, "CueCore", Color.black); }
        for (int i = 0; i < octagon.Length; i++)
        {
            float a = i * 45f * Mathf.Deg2Rad;
            octagon[i] = new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * OctagonRadius;
        }
    }

    public void Hide()
    {
        ringsUsed = linesUsed = dotsUsed = coresUsed = 0;
        HideUnused();
    }

    public void Draw(MotionCueModel cue, float unitsPerTan)
    {
        ringsUsed = linesUsed = dotsUsed = coresUsed = 0;
        if (unitsPerTan > 0f) { Place(cue, unitsPerTan, unitsPerTan * Mathf.Deg2Rad); }
        HideUnused();
    }

    private void Place(MotionCueModel cue, float unitsPerTan, float unitsPerDeg)
    {
        Vector2[] home = HomeOf(cue.Variant, unitsPerTan);
        Vector2 tip = cue.Smoothed * unitsPerDeg;
        switch (cue.CueRule)
        {
            case MotionCueModel.Rule.Turn:
                if (cue.Shown) { foreach (Vector2 h in home) { PutDot(h + cue.Offset * unitsPerDeg, DotSize); } }
                break;
            case MotionCueModel.Rule.Line:
                if (!cue.Shown && !KeepDots) { break; }
                foreach (Vector2 h in home)
                {
                    if (cue.Shown) { PutLine(lines[linesUsed++], h, h + tip, LineWidth); }
                    PutDot(h, DotSize);
                }
                break;
            case MotionCueModel.Rule.Trail:
                if (!cue.Shown && !KeepDots) { break; }
                foreach (Vector2 h in home)
                {
                    if (cue.Shown) { PutLine(lines[linesUsed++], h, h + tip, DotSize); }
                    PutDot(h, DotSize);
                    if (!cue.Shown) { continue; }
                    PutDot(h + tip, DotSize);
                    PutLine(cores[coresUsed++], h, h + tip, CoreSize);
                }
                break;
            default:
                float centre = Mathf.Tan(MotionCueModel.WindowCentreDeg * Mathf.Deg2Rad) * unitsPerTan;
                float radius = Mathf.Tan(MotionCueModel.WindowRadiusDeg * Mathf.Deg2Rad) * unitsPerTan;
                float scale = cue.WindowDotScale();
                foreach (Vector2 corner in Corners)
                {
                    PutRing(corner * centre, radius);
                    if (cue.Shown && scale > SmallestWindowDot) { PutDot(corner * centre + cue.WindowOffset * unitsPerDeg, WindowDotSize * scale); }
                }
                break;
        }
    }

    private Vector2[] HomeOf(MotionCueVariant variant, float unitsPerTan)
    {
        switch (variant)
        {
            case MotionCueVariant.A1: case MotionCueVariant.B1: case MotionCueVariant.C1: return Rectangle;
            case MotionCueVariant.A3: case MotionCueVariant.B3: case MotionCueVariant.C3: return EllipseFor(unitsPerTan);
            default: return octagon;
        }
    }

    // Eight dots 45° apart around the view centre; each sits at the visual angle the ellipse has in its direction.
    private Vector2[] EllipseFor(float unitsPerTan)
    {
        if (unitsPerTan == ellipseUnits) { return ellipse; }
        ellipseUnits = unitsPerTan;
        float a = Mathf.Atan(OctagonRadius / unitsPerTan) * Mathf.Rad2Deg, b = a / EllipseAspect;
        for (int i = 0; i < ellipse.Length; i++)
        {
            float t = i * 45f * Mathf.Deg2Rad;
            float bc = b * Mathf.Cos(t), aS = a * Mathf.Sin(t);
            float e = a * b / Mathf.Sqrt(bc * bc + aS * aS);
            ellipse[i] = new Vector2(Mathf.Cos(t), Mathf.Sin(t)) * (Mathf.Tan(e * Mathf.Deg2Rad) * unitsPerTan);
        }
        return ellipse;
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
        for (int i = coresUsed; i < cores.Length; i++) { cores[i].enabled = false; }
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

    private static Sprite RingSprite()
    {
        var texture = new Texture2D(RingTexture, RingTexture, TextureFormat.RGBA32, false);
        var pixels = new Color32[RingTexture * RingTexture];
        float centre = (RingTexture - 1) / 2f;
        for (int y = 0; y < RingTexture; y++)
        {
            for (int x = 0; x < RingTexture; x++)
            {
                float r = new Vector2(x - centre, y - centre).magnitude;
                float a = Mathf.Clamp01(RingHalfWidth + 0.5f - Mathf.Abs(r - RingRadius));
                pixels[y * RingTexture + x] = new Color32(255, 255, 255, (byte)(a * 255f));
            }
        }
        texture.SetPixels32(pixels);
        texture.Apply();
        return Sprite.Create(texture, new Rect(0f, 0f, RingTexture, RingTexture), new Vector2(0.5f, 0.5f));
    }
}
#endif
