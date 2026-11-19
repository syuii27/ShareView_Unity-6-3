#if UNITY_EDITOR || DEVELOPMENT_BUILD
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.XR;

// Variants compared by MotionCueDebug: A1 and A2 parallel white lines from fixed dots on an octagon, A1 showing the
// relative turn since the lines came on, A2 the relative speed through a low-pass; B1 a latitude-longitude star sphere
// around the eye, fixed in the room and turned by k times the operator's own motion all the time. Rules, parameters and
// reasons: docs/motion-cue-designs.md.
public enum MotionCueVariant { A1, A2, B1 }

// Comparison tool for the motion cue variants, kept apart from the experiment flow: it adds itself at Play start, no
// other script knows about it, and it does nothing until the right grip is pressed. Not in release builds.
// Right grip enters and leaves. Inside: A next variant, B previous; a switch restarts the segment, which also loops by
// itself. The index trigger steps the right stick through the pages in BuildPages, skipping those the variant does not
// use, and back to none.
public sealed class MotionCueDebug : MonoBehaviour
{
    // Tunable in the Inspector while the tool runs, and with the right stick. Only k is per variant; the rest is shared
    // by the variants that use it. Angles are degrees of visual angle, times are seconds.
    public int segmentStartStep = 780, segmentEndStep = 1170;   // recording 1, 60 to 90 s of replay at 13FPS
    public float[] gain = { 0.6f, 0.3f, 0.6f };   // k per variant, see MotionCueRule; A2's in seconds
    public float thresholdDeg = 2f, windowSeconds = 0.2f, holdSeconds = 0.3f;   // A1's and A2's lines, see MotionCueModel.Frame
    public float cutoffHz = 1f;   // A2's low-pass, see MotionCueRule
    public int depthLevel = 2;   // index into DepthMetres
    public float centreDeg = 50f;   // diameter of the cue-free centre, see MotionCueView.Place
    public float lineDeg = 12f;   // A1's and A2's longest line
    public float dotDeg = 2.9f, starDeg = 1f;
    // The dot sprite (CircleMaskwithblack) is white outside a black core of 0.444 of its diameter; lines are as wide as that ring.
    private const float DotRingFraction = 0.278f;
    public float starSpacingDeg = 10f;   // B1's target spacing, see MotionCueView.StarSpacing

    private const int PointAMaskIndex = 5;
    private const float KeepProjectDotsOff = 1e6f, LabelSeconds = 2.5f, HintSeconds = 7f;
    private const float StickPushed = 0.7f, StickCentred = 0.3f;
    private const BindingFlags Hidden = BindingFlags.NonPublic | BindingFlags.Instance;
    private static readonly MotionCueVariant[] Variants = (MotionCueVariant[])System.Enum.GetValues(typeof(MotionCueVariant));
    private static readonly string[] Titles = {
        "A1 lines, turn since on", "A2 lines, low-passed speed", "B1 star sphere following the operator" };
    private static readonly float[] DepthMetres = { 0.1f, 0.2f, 0.3f, 0.4f, 0.5f, 0.6f, 0.7f, 0.8f, 0.9f, 1f, 1.5f, 2f, 2.5f, 3f };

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
    private int current, lastIndex, savedMask, tuning;   // tuning: 0 for none, else pages[tuning - 1]
    private Setting[][] pages;   // each page: up and down, then left and right
    private float savedThreshold, labelUntil;
    private Quaternion prevOp, prevPart, starAnchor = Quaternion.identity;
    private Canvas depthPlane;

    // One value the right stick changes, a notch per push, within Least and Most, for the variants Uses accepts.
    private sealed class Setting
    {
        public readonly string Name;
        public readonly float Notch, Least, Most;
        public readonly System.Func<float> Get;
        public readonly System.Action<float> Set;
        public readonly System.Func<MotionCueVariant, bool> Uses;

        public Setting(string name, float notch, float least, float most, System.Func<float> get,
            System.Action<float> set, System.Func<MotionCueVariant, bool> uses)
        {
            Name = name;
            Notch = notch;
            Least = least;
            Most = most;
            Get = get;
            Set = set;
            Uses = uses;
        }
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Install()
    {
        var host = new GameObject("MotionCueDebug");
        DontDestroyOnLoad(host);
        host.AddComponent<MotionCueDebug>();
    }

    private void Awake()
    {
        BuildPages();
    }

    private void BuildPages()
    {
        System.Func<MotionCueVariant, bool> all = v => true, lines = MotionCueModel.HasLines, a2 = v => v == MotionCueVariant.A2;
        System.Func<MotionCueVariant, bool> stars = v => !MotionCueModel.HasLines(v);
        pages = new[] {
            new[] { new Setting("k", 0.1f, 0f, 1f, () => gain[current], x => gain[current] = x, all),
                new Setting("threshold", 0.5f, 0.5f, 8f, () => thresholdDeg, x => thresholdDeg = x, lines) },
            new[] { new Setting("window", 0.1f, 0.2f, 1f, () => windowSeconds, x => windowSeconds = x, lines),
                new Setting("hold", 0.1f, 0.1f, 1f, () => holdSeconds, x => holdSeconds = x, lines) },
            new[] { new Setting("depth", 1f, 0f, DepthMetres.Length - 1, () => depthLevel, x => { depthLevel = Mathf.RoundToInt(x); ApplyDepth(); }, all),
                new Setting("centre", 5f, 20f, 90f, () => centreDeg, x => centreDeg = x, all) },
            new[] { new Setting("line", 1f, 5f, 25f, () => lineDeg, x => lineDeg = x, lines),
                new Setting("dot", 0.1f, 0.5f, 6f, () => dotDeg, x => dotDeg = x, lines) },
            new[] { new Setting("cutoff", 0.1f, 0.5f, 3f, () => cutoffHz, x => cutoffHz = x, a2),
                new Setting("-", 0f, 0f, 0f, () => 0f, x => { }, v => false) },
            new[] { new Setting("spacing", 1f, 6f, 20f, () => starSpacingDeg, x => starSpacingDeg = x, stars),
                new Setting("star", 0.1f, 0.5f, 4f, () => starDeg, x => starDeg = x, stars) },
        };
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

    // B1's stars take the heading at this first frame as their frame and, but for the operator's turn, stay in the room
    // from here on; the segment's own restarts keep the anchor. Pitch and roll are left out so the grid's poles stay
    // vertical whatever the head did when the variant was switched.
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
        Setting setting = pages[tuning - 1][upDown ? 0 : 1];
        if (!setting.Uses(Variants[current])) { return; }
        float changed = Mathf.Clamp(setting.Get() + notches * setting.Notch, setting.Least, setting.Most);
        // Every notch and bound is a multiple of 0.1, so this only clears float drift.
        setting.Set(Mathf.Round(changed * 10f) / 10f);
        Announce();
    }

    public void NextTuning()
    {
        do { tuning = (tuning + 1) % (pages.Length + 1); } while (tuning != 0 && !PageInUse(tuning));
        Announce();
    }

    private bool PageInUse(int page)
    {
        foreach (Setting setting in pages[page - 1])
        {
            if (setting.Uses(Variants[current])) { return true; }
        }
        return false;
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
        Vector3 relative = Vector3.zero, operatorStep = Vector3.zero;
        if (index < segmentStartStep || index >= end) { RestartSegment(); }
        else
        {
            Quaternion op = (Quaternion)rotationField.GetValue(cam), part = cam.subcamera.transform.rotation;
            bool arrived = index != lastIndex;
            if (rotationValid)
            {
                Quaternion shown = pacer.Advance(op, arrived, Time.deltaTime);
                relative = MotionCueModel.RelativeStep(prevOp, shown, prevPart, part);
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
        model.Frame(Time.deltaTime, relative, operatorStep, Rule());
        view.StarSpacing = starSpacingDeg;
        view.DotDeg = dotDeg;
        view.LineWidthDeg = dotDeg * DotRingFraction;
        view.StarDeg = starDeg;
        view.Draw(model, (float)unitsPerTan.Invoke(cam, null), Quaternion.Inverse(starAnchor) * cam.subcamera.transform.rotation,
            centreDeg, lineDeg);
        if (label.activeSelf && Time.time >= labelUntil) { label.SetActive(false); }
    }

    private MotionCueRule Rule()
    {
        return new MotionCueRule
        {
            ThresholdDeg = thresholdDeg,
            WindowSeconds = windowSeconds,
            HoldSeconds = holdSeconds,
            Gain = gain[current],
            LineDeg = lineDeg,
            CutoffHz = cutoffHz,
        };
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
        ShowLabel(Describe() + "\nA next  B prev  Grip exit\nTrigger: stick for k and threshold, window and hold, depth and " +
            "centre, line and dot, T and width, spacing and star, nothing", HintSeconds);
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
        if (tuning != 0 && !PageInUse(tuning)) { tuning = 0; }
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
        view.MoveTo(plane);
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
        Debug.Log("MotionCueDebug: " + text.Replace("\n", "  "));
    }

    private string Describe()
    {
        MotionCueVariant variant = Variants[current];
        string text = Titles[current] + PageName() + "\n";
        text += "k " + Number(gain[current]) + (variant == MotionCueVariant.A2 ? " s" : "");
        if (MotionCueModel.HasLines(variant))
        {
            text += "  threshold " + Number(thresholdDeg) + " deg in " + Number(windowSeconds) + " s (" +
                Number(thresholdDeg / windowSeconds) + " deg/s)  hold " + Number(holdSeconds) + " s";
        }
        text += "\n";
        if (!MotionCueModel.HasLines(variant))
        {
            view.StarSpacing = starSpacingDeg;
            int latitude = view.LatitudeDivisions;
            text += "grid " + view.StarTotal + " (lat " + latitude + " / lon " + (2 * latitude) + ", target " +
                Number(MotionCueView.ClampSpacing(starSpacingDeg)) + " deg, step " + Number(180f / latitude) + " deg)  star " +
                Number(starDeg) + " deg\n";
        }
        else
        {
            text += "line " + Number(lineDeg) + " deg, dots at " + Number(centreDeg * 0.5f + lineDeg) + " deg  dot " + Number(dotDeg) +
                " deg  width " + Number(dotDeg * DotRingFraction) + " deg";
            if (variant == MotionCueVariant.A2) { text += "  low-pass " + Number(cutoffHz) + " Hz"; }
            text += "\n";
        }
        return text + "depth " + DepthMetres[depthLevel].ToString("0.0") + " m  centre " + Number(centreDeg) + " deg";
    }

    private string PageName()
    {
        if (tuning == 0) { return ""; }
        Setting[] page = pages[tuning - 1];
        return "  [stick up/down: " + NameFor(page[0]) + ", left/right: " + NameFor(page[1]) + "]";
    }

    private string NameFor(Setting setting)
    {
        return setting.Uses(Variants[current]) ? setting.Name : "-";
    }

    private static string Number(float value)
    {
        return value.ToString("0.##");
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
        rect.sizeDelta = new Vector2(760f, 340f);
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
        labelText.fontSize = 30f;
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

// The values a MotionCueModel needs each frame. Angles are degrees, times seconds.
public struct MotionCueRule
{
    public float ThresholdDeg, WindowSeconds, HoldSeconds;   // A1's and A2's lines, see MotionCueModel.Frame
    // k. A1: line degrees per degree of relative turn. A2: line degrees per degree a second of relative speed, so in
    // seconds. Stars: their turn per degree of the operator's turn.
    public float Gain;
    public float LineDeg;   // A1's and A2's tips stay within this of their dots
    // A2's second-order Butterworth low-pass on the speed. The replay's steps and repeated frames put most of their
    // unevenness above 3 Hz and the operator's turns sit mostly under 1 Hz (docs/cue-optimization.md); a lower cutoff
    // twitches less and lags more.
    public float CutoffHz;
}

// The rules of one cue, without drawing, run once per rendered frame. Turns are rotation vectors: the axis times the
// angle in degrees, in view coordinates unless said otherwise. A1's and A2's eight lines are parallel and equally long and
// point where the relative turn carries the view centre, which is against the picture's flow; roll leaves it in place.
// A1 is a turn cue: gain times that shift added up since the lines came on. A2 is a speed cue: gain times its speed. B1's
// stars turn against the head in full (MotionCueView.Place) and by gain times the operator's own turn, both all the time,
// with no gate and no smoothing: in the participant's view they move by k times the operator's turn less the head's.
public sealed class MotionCueModel
{
    public MotionCueVariant Variant { get; private set; }
    public bool Shown { get; private set; }       // A1's and A2's lines are out
    public Vector2 Tip { get; private set; }   // the lines' run from dot to tip, x right and y up, in degrees
    public Quaternion StarTurn { get; private set; }   // the star sphere, turned in the star anchor's coordinates

    private readonly Queue<KeyValuePair<float, Vector3>> recent = new Queue<KeyValuePair<float, Vector3>>();
    private const float LongestPiece = 1f / 240f;   // A2's low-pass is stepped in pieces no longer than this
    private Vector2 speed, speedRate;   // A2's low-passed speed in degrees a second, and its rate of change
    private float time, lastAbove;

    public static bool HasLines(MotionCueVariant variant)
    {
        return variant == MotionCueVariant.A1 || variant == MotionCueVariant.A2;
    }

    // How the operator's picture turned in the participant's view between two samples, about all three axes. The two
    // view changes are combined as in VRHostCameraControl.ChangetheDotPosition.
    public static Vector3 RelativeStep(Quaternion prevOp, Quaternion op, Quaternion prevPart, Quaternion part)
    {
        Quaternion partDelta = Quaternion.Inverse(prevPart) * part;
        Quaternion opDelta = Quaternion.Inverse(prevOp) * op;
        return TurnVector(Quaternion.Inverse(partDelta) * opDelta);
    }

    // The operator's turn between two world rotations, about axes fixed to anchor (the star anchor), so neither the
    // star sphere's turn nor anything else here changes when the participant turns.
    public static Vector3 OperatorStep(Quaternion previous, Quaternion current, Quaternion anchor)
    {
        return TurnVector(Quaternion.Inverse(anchor) * current * Quaternion.Inverse(previous) * anchor);
    }

    // A rotation as a rotation vector, the shorter way round.
    public static Vector3 TurnVector(Quaternion q)
    {
        q = Quaternion.Normalize(q);
        Vector3 axis = new Vector3(q.x, q.y, q.z) * (q.w < 0f ? -1f : 1f);
        float length = axis.magnitude;
        if (length == 0f) { return Vector3.zero; }
        return axis * (2f * Mathf.Atan2(length, Mathf.Abs(q.w)) * Mathf.Rad2Deg / length);
    }

    // Where a small turn carries the view centre, in degrees, x right and y up: a turn about y moves it sideways, one
    // about x up or down, one about the view axis not at all.
    public static Vector2 CentreShift(Vector3 turn)
    {
        return new Vector2(turn.y, -turn.x);
    }

    public void Begin(MotionCueVariant variant)
    {
        Variant = variant;
        Shown = false;
        Tip = Vector2.zero;
        StarTurn = Quaternion.identity;
        recent.Clear();
        speed = speedRate = Vector2.zero;
        time = 0f;
        lastAbove = float.NegativeInfinity;
    }

    // relative: the relative turn since the last frame (RelativeStep), what the lines show. operatorStep: the operator's
    // own turn since then (OperatorStep), what the stars add k of. The lines come on while the relative turn within the
    // last WindowSeconds reaches ThresholdDeg and go off HoldSeconds after it falls below. The window adds up the frames'
    // turns, which stands for the net turn as the angles are small, so turning back and forth within it cancels.
    public void Frame(float dt, Vector3 relative, Vector3 operatorStep, MotionCueRule rule)
    {
        time += dt;
        if (!HasLines(Variant))
        {
            float angle = operatorStep.magnitude;
            if (angle > 0f)
            {
                StarTurn = Quaternion.Normalize(Quaternion.AngleAxis(angle * rule.Gain, operatorStep / angle) * StarTurn);
            }
            return;
        }
        recent.Enqueue(new KeyValuePair<float, Vector3>(time, relative));
        while (recent.Count > 1 && recent.Peek().Key <= time - rule.WindowSeconds) { recent.Dequeue(); }
        float turned = Since(time - rule.WindowSeconds).magnitude;
        bool above = turned > 0f && turned >= rule.ThresholdDeg;
        if (above) { lastAbove = time; }
        bool held = time - lastAbove < rule.HoldSeconds;
        // A2's low-pass runs while the lines are off too, so it is settled when they come on.
        if (Variant == MotionCueVariant.A2 && dt > 0f) { LowPass(CentreShift(relative) / dt, rule.CutoffHz, dt); }
        ShowWhileHeld(above, held);
        if (!Shown) { return; }
        // A1 adds up from the moment the lines came on and stops at the limit.
        Vector2 tip = Variant == MotionCueVariant.A1 ? Tip + CentreShift(relative) * rule.Gain : speed * rule.Gain;
        Tip = Vector2.ClampMagnitude(tip, rule.LineDeg);
    }

    private Vector3 Since(float start)
    {
        Vector3 sum = Vector3.zero;
        foreach (KeyValuePair<float, Vector3> change in recent)
        {
            if (change.Key > start) { sum += change.Value; }
        }
        return sum;
    }

    // Second-order Butterworth, stepped semi-implicitly: the rate of change of speedRate is
    // w^2 (input - speed) - sqrt(2) w speedRate, with w the cutoff in radians a second.
    private void LowPass(Vector2 input, float cutoffHz, float dt)
    {
        float w = 2f * Mathf.PI * cutoffHz;
        int pieces = Mathf.Max(1, Mathf.CeilToInt(dt / LongestPiece));
        float h = dt / pieces;
        for (int i = 0; i < pieces; i++)
        {
            speedRate += (w * w * (input - speed) - Mathf.Sqrt(2f) * w * speedRate) * h;
            speed += speedRate * h;
        }
    }

    // A1's and A2's lines: on at the threshold, starting from their dots; off once the hold runs out.
    private void ShowWhileHeld(bool above, bool held)
    {
        if (above && !Shown)
        {
            Shown = true;
            Tip = Vector2.zero;
        }
        else if (Shown && !held)
        {
            Tip = Vector2.zero;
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

// Draws a MotionCueModel on the cue plane (Image_Mask1, or a scaled copy of it, see MoveTo). Marks are placed as
// directions and projected onto the plane, so positions, lengths and sizes are visual angles wherever they are: the
// flat plane stretches a small angle away from its centre by 1/cos^2 outward and 1/cos sideways. Angles from the centre
// are seen from midway between the eyes. Stars are not on the plane but on a sphere around the eye with the plane's
// distance as its radius, each facing the eye, as in a real star field: the same size and round everywhere, at the same
// distance for both eyes. The images are created once and reused.
public sealed class MotionCueView
{
    private const float PlaneZ = -2f, SmallestStar = 0.03f;
    // The star grid covers the whole sphere, turned against the head and by the cue, so no turn ever reaches an edge.
    // No star inside the clear circle; stars grow from nothing at its edge to full size StarFadeDeg further out.
    // StarsPrepared images are made up front, more than the default spacing draws (about 250); finer grids add what
    // they need.
    private const int StarsPrepared = 400;
    private const float LeastSpacingDeg = 6f, MostSpacingDeg = 20f;
    private const float StarFadeDeg = 5f, StarOuterDeg = 75f, NearestPlaneCos = 0.1f;
    private static readonly float CosOuter = Mathf.Cos(StarOuterDeg * Mathf.Deg2Rad);
    // Lines behind dots and stars.
    private readonly Image[] lines = new Image[8], dots = new Image[8];
    private readonly List<Image> stars = new List<Image>(StarsPrepared);
    private int linesUsed, dotsUsed, starsUsed;
    private float unitsPerTan;   // also the eye's distance from the plane in the plane's own units
    private Vector3[] starField;
    public int LatitudeDivisions { get; private set; }
    public float DotDeg { get; set; }
    public float LineWidthDeg { get; set; }
    public float StarDeg { get; set; }

    public static float ClampSpacing(float deg)
    {
        return Mathf.Clamp(deg, LeastSpacingDeg, MostSpacingDeg);
    }

    // The grid's target spacing in degrees; the grid is rebuilt only when it gives another number of steps.
    public float StarSpacing
    {
        set
        {
            int latitudeDivisions = Mathf.RoundToInt(180f / ClampSpacing(value));
            if (latitudeDivisions == LatitudeDivisions) { return; }
            LatitudeDivisions = latitudeDivisions;
            starField = BuildLatLonGrid(latitudeDivisions);
        }
    }

    public int StarTotal { get { return starField.Length; } }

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

    public void MoveTo(Transform plane)
    {
        foreach (Image[] group in new[] { lines, dots })
        {
            foreach (Image image in group) { image.transform.SetParent(plane, false); }
        }
        foreach (Image star in stars) { star.transform.SetParent(plane, false); }
    }

    // headTurn: the participant's head rotation since the star anchor was set. centreDeg: the diameter of the cue-free
    // centre. lineDeg: A1's and A2's longest line.
    public void Draw(MotionCueModel cue, float unitsPerTan, Quaternion headTurn, float centreDeg, float lineDeg)
    {
        linesUsed = dotsUsed = starsUsed = 0;
        this.unitsPerTan = unitsPerTan;
        if (unitsPerTan > 0f) { Place(cue, headTurn, centreDeg * 0.5f, lineDeg); }
        HideUnused();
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

    // No mark enters the clear circle of radius clearDeg. A1's and A2's dots sit lineDeg outside it and a line is at
    // most lineDeg long; the stars are left out inside it.
    private void Place(MotionCueModel cue, Quaternion headTurn, float clearDeg, float lineDeg)
    {
        if (!MotionCueModel.HasLines(cue.Variant))
        {
            PutStars(Quaternion.Inverse(headTurn) * cue.StarTurn, clearDeg);
            return;
        }
        float length = cue.Tip.magnitude, off = (clearDeg + lineDeg) * Mathf.Deg2Rad;
        for (int i = 0; i < dots.Length; i++)
        {
            float around = i * 45f * Mathf.Deg2Rad;
            Vector3 dot = new Vector3(Mathf.Sin(off) * Mathf.Cos(around), Mathf.Sin(off) * Mathf.Sin(around), Mathf.Cos(off));
            if (cue.Shown && length > 0f) { PutLine(dot, Along(dot, cue.Tip / length, length)); }
            PutMark(dots[dotsUsed++], dot, DotDeg);
        }
    }

    // The direction deg away from the unit direction from, heading the way heading points on the plane. Each line keeps
    // that heading all along as it is a great circle, so lines with the same heading are parallel on the plane.
    private static Vector3 Along(Vector3 from, Vector2 heading, float deg)
    {
        Vector3 flat = new Vector3(heading.x, heading.y, 0f);
        Vector3 tangent = (flat - Vector3.Dot(flat, from) * from).normalized;
        float rad = deg * Mathf.Deg2Rad;
        return from * Mathf.Cos(rad) + tangent * Mathf.Sin(rad);
    }

    // turn: the star sphere's rotation into view coordinates. Each star sits at its direction on the sphere, which in the
    // plane's coordinates has the eye at (0, 0, -unitsPerTan), and faces the eye.
    private void PutStars(Quaternion turn, float clearDeg)
    {
        foreach (Vector3 s in starField)
        {
            Vector3 d = turn * s;   // a unit vector, so d.z is the cosine of its angle from the view centre
            if (d.z < CosOuter) { continue; }
            float beyondDeg = Mathf.Acos(Mathf.Min(d.z, 1f)) * Mathf.Rad2Deg - clearDeg;
            if (beyondDeg <= 0f) { continue; }
            float scale = MotionCueModel.EdgeScale(beyondDeg, StarFadeDeg);
            if (scale <= SmallestStar) { continue; }
            if (starsUsed == stars.Count) { AddStar(stars[0], stars[0].transform.parent); }
            Image star = stars[starsUsed++];
            star.rectTransform.localPosition = (d - Vector3.forward) * unitsPerTan;
            star.rectTransform.localRotation = Quaternion.LookRotation(d);
            star.rectTransform.sizeDelta = Vector2.one * (StarDeg * scale * Mathf.Deg2Rad * unitsPerTan);
            star.enabled = true;
        }
    }

    private Vector2 OnPlane(Vector3 d)
    {
        return new Vector2(d.x, d.y) * (unitsPerTan / d.z);
    }

    // A round mark sizeDeg across at the unit direction d: on the plane an ellipse with its long axis pointing outward.
    private void PutMark(Image mark, Vector3 d, float sizeDeg)
    {
        Vector2 at = OnPlane(d);
        float across = sizeDeg * Mathf.Deg2Rad * unitsPerTan / d.z;
        mark.rectTransform.localPosition = new Vector3(at.x, at.y, PlaneZ);
        mark.rectTransform.localRotation = Quaternion.Euler(0f, 0f, Mathf.Atan2(at.y, at.x) * Mathf.Rad2Deg);
        mark.rectTransform.sizeDelta = new Vector2(across / d.z, across);
        mark.enabled = true;
    }

    // A straight line on the plane is a great circle, the shortest way from dot to tip. Its width is measured across it
    // at its middle.
    private void PutLine(Vector3 from, Vector3 to)
    {
        Vector3 across = Vector3.Cross(from, to);
        if (across.sqrMagnitude < 1e-10f || to.z < NearestPlaneCos) { return; }
        Vector3 middle = (from + to).normalized, side = across.normalized * (LineWidthDeg * 0.5f * Mathf.Deg2Rad);
        float width = (OnPlane((middle + side).normalized) - OnPlane((middle - side).normalized)).magnitude;
        Vector2 a = OnPlane(from), b = OnPlane(to), d = b - a, centre = (a + b) * 0.5f;
        Image line = lines[linesUsed++];
        line.rectTransform.localPosition = new Vector3(centre.x, centre.y, PlaneZ);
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
