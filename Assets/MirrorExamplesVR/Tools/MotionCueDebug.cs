#if UNITY_EDITOR || DEVELOPMENT_BUILD
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.XR;

// Variants compared by MotionCueDebug: A1 parallel white lines from fixed dots on an octagon, showing the relative turn
// since the low-passed relative speed reached a threshold; B1 a latitude-longitude star sphere around the eye, fixed in
// the room and turned by k times the operator's own motion all the time; C1 to C4 keep B1's stars in the room, each
// star or cell with a line of fixed length along the picture's flow there, its dashes drifting against the flow.
// C1's lines run from the stars, the others are centred between them (TrailAnchor). C3 and C4 have longer lines and
// dashes that move without stopping, kept whole outside the clear centre (LineLook).
// Rules, parameters and reasons: docs/motion-cue-designs.md, layouts: docs/star-layout.md.
public enum MotionCueVariant { A1, B1, C1, C2, C3, C4 }

// How one C variant's lines look and move, tunable in the Inspector while the tool runs. Angles are degrees of visual
// angle.
[System.Serializable]
public class LineLook
{
    [Tooltip("Opacity at full speed; also the menu's page 5.")] public float opacity = 1f;
    public float lengthDeg = 5f, widthDeg = 0.5f;
    [Tooltip("From one dash to the next along the line.")] public float dashPeriodDeg = 2.5f;
    [Tooltip("Each end fades in over this length. With length less this equal to the dash period, a line's total brightness stays even as dashes pass.")]
    public float taperDeg = 1f;
    [Tooltip("Dashes go by the smoothed speed held through repeated frames instead of this frame's turn, so they do not stop and start.")]
    public bool steadyDrift;
    [Tooltip("A line any part of which would enter the clear centre is not drawn, and none narrows near it: it fades in by opacity where the stars grow instead of being cut and shrunk.")]
    public bool keepWhole;
}

// Where C's lines sit: on the stars, or at the centres of the latitude-longitude grid's cells, clear of the stars
// (MotionCueView.BuildCellPoints).
public enum TrailAnchor { Stars, Cells }

// Comparison tool for the motion cue variants, kept apart from the experiment flow: it adds itself at Play start, no
// other script knows about it, and it does nothing until the right grip is pressed. Not in release builds.
// Right grip enters; pressing it again does nothing, so a tuning run cannot be left by accident, and stopping Play
// leaves. Inside: A next variant, B previous; a switch restarts the segment, which also loops by itself. The index
// trigger steps the right stick through none and the pages in BuildPages, the same for every variant.
public sealed class MotionCueDebug : MonoBehaviour
{
    // Tunable in the Inspector while the tool runs; those in BuildPages also with the right stick. k, depth and C's
    // lineLooks are per variant; the rest is shared by the variants that use it. Angles are degrees of visual angle,
    // times are seconds.
    public int segmentStartStep = 780, segmentEndStep = 1170;   // recording 1, 60 to 90 s of replay at 13FPS
    public float[] gain = { 0.6f, 0f, 1f, 1f, 1f, 1f };   // k per variant, see MotionCueRule; B's 0 is stars alone
    public float thresholdDegPerSec = 8f;   // A1's lines, see MotionCueRule
    public float cutoffHz = 1f;   // the low-pass on the relative speed that A1 tests, see MotionCueRule
    // Per variant, an index into DepthMetres: A1 0.3 m, where the dropdown's dots are; the stars 0.8 m.
    public int[] depthLevel = { 2, 7, 7, 7, 7, 7 };
    public float centreDeg = 50f;   // diameter of the cue-free centre, see MotionCueView.Place
    // How far below the view axis the cue-free centre sits. The headset shows 44 degrees up and 55 down from the axis
    // (each eye's projection, read while worn), so the middle of what is seen is 5.5 degrees below it.
    public float centreDownDeg = 5.5f;
    public float lineDeg = 12f;   // A1's longest line
    public float dotDeg = 2.9f, starDeg = 1f;
    // The dot sprite (CircleMaskwithblack) is white outside a black core of 0.444 of its diameter; lines are as wide as that ring.
    private const float DotRingFraction = 0.278f;
    public float starSpacingDeg = 15f;   // the stars' target spacing, see MotionCueView.SetStars
    // Stars and lines grow from nothing at the clear centre's edge to full size this far beyond it; none further out
    // from the view centre than starOuterDeg.
    public float starFadeDeg = 5f, starOuterDeg = 75f;
    // The picture's flow speed at a C line (degrees a second) from which it shows and at which it is full, see
    // MotionCueView.PutTrails.
    public float trailFadeFromDegPerSec = 5f, trailFadeToDegPerSec = 30f;
    public float trailShowSmoothing = 0.1f;   // the time constant of the speed that shows C's lines, see MotionCueRule
    // The time constant of the speed that turns C's lines, and how long it holds through repeated frames, see
    // MotionCueModel.
    public float flowSmoothing = 0.2f, stillHold = 0.17f;
    // A frame moves dashes at most this share of a period; a line narrower than thinnestLineDeg fades instead of
    // narrowing further, see MotionCueView.
    public float mostDashStep = 0.45f, thinnestLineDeg = 0.1f;
    // Show C's lines by how much faster the operator turns than the participant's head, see MotionCueView.PutTrails.
    public bool trailsByDifference;
    // C1 to C4 in order. C1 and C2 as they were (C2 at half opacity, less conspicuous). C3 and C4 follow one rule from
    // their length L: dash period 0.75 L and each end's fade 0.25 L, so length less one end's fade equals the period and
    // a line's total brightness stays even as dashes pass. C4 is shorter, leaving clearer gaps where rows of lines
    // close up (docs/line-look.md).
    public LineLook[] lineLooks =
    {
        new LineLook(),
        new LineLook { opacity = 0.5f },
        new LineLook { opacity = 0.5f, lengthDeg = 10f, dashPeriodDeg = 7.5f, taperDeg = 2.5f, steadyDrift = true,
            keepWhole = true },
        new LineLook { opacity = 0.5f, lengthDeg = 8f, dashPeriodDeg = 6f, taperDeg = 2f, steadyDrift = true,
            keepWhole = true },
    };

    private const int PointAMaskIndex = 5;
    private const float KeepProjectDotsOff = 1e6f, LabelSeconds = 2.5f, HintSeconds = 7f;
    private const float StickPushed = 0.7f, StickCentred = 0.3f;
    private const BindingFlags Hidden = BindingFlags.NonPublic | BindingFlags.Instance;
    private static readonly MotionCueVariant[] Variants = (MotionCueVariant[])System.Enum.GetValues(typeof(MotionCueVariant));
    private const string Degree = "°", Current = "<color=#FFD54A>", Hint = "<size=80%><color=#BBBBBB>";
    private static readonly string[] Titles = { "A1 turn lines", "B1 stars", "C1 trails from stars",
        "C2 trails between stars", "C3 10° lines, 7.5° dashes", "C4 8° lines, 6° dashes" };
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
    private Setting[][] pages;   // each page: the stick changes the first of its settings the variant uses
    private float savedThreshold, labelUntil;
    private Quaternion prevOp, prevPart, starAnchor = Quaternion.identity;
    private Canvas depthPlane;

    // One value the right stick changes, a notch per push, within Least and Most, for the variants Uses accepts. Shown
    // is the value as the label writes it, with its unit.
    private sealed class Setting
    {
        public readonly string Name;
        public readonly float Notch, Least, Most;
        public readonly System.Func<float> Get;
        public readonly System.Action<float> Set;
        public readonly System.Func<MotionCueVariant, bool> Uses;
        public readonly System.Func<string> Shown;

        public Setting(string name, float notch, float least, float most, System.Func<float> get,
            System.Action<float> set, System.Func<MotionCueVariant, bool> uses, System.Func<string> shown)
        {
            Name = name;
            Notch = notch;
            Least = least;
            Most = most;
            Get = get;
            Set = set;
            Uses = uses;
            Shown = shown;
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

    // k, depth, size, the stars' spacing (which sets their number) and C's lines' opacity. The size page holds the dots'
    // size for A1 and the stars' for the others, two values on one page; the spacing page does nothing for A1, the
    // opacity page nothing for A1 and B.
    private void BuildPages()
    {
        System.Func<MotionCueVariant, bool> all = v => true, lines = MotionCueModel.HasLines;
        System.Func<MotionCueVariant, bool> stars = v => !MotionCueModel.HasLines(v);
        pages = new[] {
            new[] { new Setting("k", 0.1f, 0f, 1f, () => gain[current], x => gain[current] = x, all,
                () => Number(gain[current])) },
            new[] { new Setting("depth", 1f, 0f, DepthMetres.Length - 1, () => depthLevel[current],
                x => { depthLevel[current] = Mathf.RoundToInt(x); ApplyDepth(); }, all,
                () => DepthMetres[depthLevel[current]].ToString("0.0") + " m") },
            new[] { new Setting("size", 0.1f, 0.5f, 6f, () => dotDeg, x => dotDeg = x, lines, () => Number(dotDeg) + Degree),
                new Setting("size", 0.1f, 0.5f, 4f, () => starDeg, x => starDeg = x, stars, () => Number(starDeg) + Degree) },
            new[] { new Setting("spacing", 1f, 6f, 20f, () => starSpacingDeg, x => starSpacingDeg = x, stars, SpacingShown) },
            new[] { new Setting("opacity", 0.1f, 0.1f, 1f, () => Look().opacity, x => Look().opacity = x,
                MotionCueModel.HasTrails, () => Number(Look().opacity)) },
        };
    }

    // The current variant's line look; only for C variants.
    private LineLook Look()
    {
        return lineLooks[current - (int)MotionCueVariant.C1];
    }

    // Some notches give the same grid, so the count shows whether one changed anything.
    private string SpacingShown()
    {
        view.SetStars(starSpacingDeg, MotionCueModel.Anchors(Variants[current]));
        return Number(starSpacingDeg) + Degree + ", " + view.StarTotal + " stars";
    }

    public void Open()
    {
        if (!active && !entering) { StartCoroutine(Enter()); }
    }

    public void Next() { Show(current + 1); }

    public void Previous() { Show(current - 1); }

    private void Replay()
    {
        RestartSegment();
        AnchorStars();
        ShowLabel(Describe(true), LabelSeconds);
    }

    // The stars take the heading at this first frame as their frame and, but for B's share of the operator's turn, stay
    // in the room from here on; the segment's own restarts keep the anchor. Pitch and roll are left out so the grid's
    // poles stay vertical whatever the head did when the variant was switched.
    private void AnchorStars()
    {
        starAnchor = Quaternion.Euler(0f, cam.subcamera.transform.eulerAngles.y, 0f);
    }

    // Only forward and back count, one notch per push: the stick has to come back to the centre before the next one.
    public void Stick(Vector2 value)
    {
        if (stickAway) { stickAway = value.magnitude > StickCentred; return; }
        if (tuning == 0 || Mathf.Abs(value.y) < StickPushed) { return; }
        stickAway = true;
        Setting setting = Active(tuning);
        if (setting == null) { ShowLabel(Describe(true), LabelSeconds); return; }
        float changed = Mathf.Clamp(setting.Get() + Mathf.Sign(value.y) * setting.Notch, setting.Least, setting.Most);
        // Every notch and bound is a multiple of 0.1, so this only clears float drift.
        setting.Set(Mathf.Round(changed * 10f) / 10f);
        Announce();
    }

    public void NextTuning()
    {
        tuning = (tuning + 1) % (pages.Length + 1);
        Announce();
    }

    // The setting the stick changes on this page for the current variant, or null if the variant uses none of them.
    private Setting Active(int page)
    {
        foreach (Setting setting in pages[page - 1])
        {
            if (setting.Uses(Variants[current])) { return setting; }
        }
        return null;
    }

    private void Update()
    {
        InputDevice right = InputDevices.GetDeviceAtXRNode(XRNode.RightHand);
        bool grip = Pressed(right, CommonUsages.gripButton, ref gripDown);
        bool a = Pressed(right, CommonUsages.primaryButton, ref aDown);
        bool b = Pressed(right, CommonUsages.secondaryButton, ref bDown);
        bool trigger = Pressed(right, CommonUsages.triggerButton, ref triggerDown);
        if (grip) { Open(); }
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
        Vector3 relative = Vector3.zero, operatorStep = Vector3.zero, viewStep = Vector3.zero, headStep = Vector3.zero;
        float? stepDeg = null;
        if (index < segmentStartStep || index >= end) { RestartSegment(); }
        else
        {
            Quaternion op = (Quaternion)rotationField.GetValue(cam), part = cam.subcamera.transform.rotation;
            bool arrived = index != lastIndex;
            if (rotationValid)
            {
                Quaternion shown = pacer.Advance(op, arrived, Time.deltaTime);
                if (arrived) { stepDeg = pacer.StepDeg; }
                relative = MotionCueModel.RelativeStep(prevOp, shown, prevPart, part);
                operatorStep = MotionCueModel.OperatorStep(prevOp, shown, starAnchor);
                viewStep = MotionCueModel.ViewStep(prevOp, shown);
                headStep = MotionCueModel.ViewStep(prevPart, part);   // the head's turn about its own axes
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
        model.Frame(Time.deltaTime, relative, operatorStep, viewStep, headStep, stepDeg, Rule());
        view.SetStars(starSpacingDeg, MotionCueModel.Anchors(Variants[current]));
        view.DotDeg = dotDeg;
        view.LineWidthDeg = dotDeg * DotRingFraction;
        view.StarDeg = starDeg;
        view.TrailFadeFromDegPerSec = trailFadeFromDegPerSec;
        view.TrailFadeToDegPerSec = trailFadeToDegPerSec;
        view.Look = MotionCueModel.HasTrails(Variants[current]) ? Look() : null;
        view.TrailsByDifference = trailsByDifference;
        view.StarFadeDeg = starFadeDeg;
        view.StarOuterDeg = starOuterDeg;
        view.MostDashStep = mostDashStep;
        view.CentreDownDeg = centreDownDeg;
        view.ThinnestTrailDeg = thinnestLineDeg;
        view.Draw(model, (float)unitsPerTan.Invoke(cam, null), Quaternion.Inverse(starAnchor) * cam.subcamera.transform.rotation,
            centreDeg, lineDeg);
        if (label.activeSelf && Time.time >= labelUntil) { label.SetActive(false); }
    }

    private MotionCueRule Rule()
    {
        return new MotionCueRule
        {
            ThresholdDegPerSec = thresholdDegPerSec,
            Gain = gain[current],
            LineDeg = lineDeg,
            CutoffHz = cutoffHz,
            ShowSmoothing = trailShowSmoothing,
            FlowSmoothing = flowSmoothing,
            StillHold = stillHold,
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
        ShowLabel(Describe(true) + "\n" + Hint + "A/B variant   Trigger page   Fwd/back value", HintSeconds);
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
        float metres = DepthMetres[depthLevel[current]], scale = metres / nearMetres;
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
        ShowLabel(Describe(true), LabelSeconds);
        Debug.Log("MotionCueDebug: " + Describe(false).Replace("\n", "  "));
    }

    // The variant, then a line for each page it uses: number, name and value, the current page highlighted. A page the
    // variant does not use is left out unless it is the current one.
    private string Describe(bool highlight)
    {
        var text = new System.Text.StringBuilder(Titles[current]);
        for (int page = 1; page <= pages.Length; page++)
        {
            Setting setting = Active(page);
            if (setting == null && page != tuning) { continue; }
            string line = page + " " + (setting != null ? setting.Name + " " + setting.Shown() : pages[page - 1][0].Name + " not used");
            text.Append('\n').Append(highlight && page == tuning ? Current + line + "</color>" : line);
        }
        return text.ToString();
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
        rect.sizeDelta = new Vector2(520f, 250f);
        rect.localPosition = new Vector3(0f, 0.21f, 0.8f);
        rect.localScale = Vector3.one * 0.001f;
        label.AddComponent<Image>().color = new Color(0f, 0f, 0f, 0.7f);
        var text = new GameObject("Text", typeof(RectTransform));
        text.layer = layer;
        text.transform.SetParent(label.transform, false);
        var textRect = (RectTransform)text.transform;
        textRect.anchorMin = Vector2.zero;
        textRect.anchorMax = Vector2.one;
        textRect.offsetMin = new Vector2(30f, 20f);
        textRect.offsetMax = new Vector2(-30f, -20f);
        labelText = text.AddComponent<TextMeshProUGUI>();
        labelText.fontSize = 30f;
        labelText.alignment = TextAlignmentOptions.TopLeft;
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

// The values a MotionCueModel needs each frame. Angles are degrees, times seconds.
public struct MotionCueRule
{
    // A1's lines are out while the low-passed relative speed is at least this many degrees a second.
    public float ThresholdDegPerSec;
    // k. A1: line degrees per degree of relative turn. B: the stars' turn per degree of the operator's turn. C: the
    // dashes' drift per degree of the picture's flow at their line.
    public float Gain;
    public float LineDeg;   // A1's tips stay within this of their dots
    // The second-order Butterworth low-pass on the relative speed that A1 tests. The replay's steps and repeated frames
    // put most of their unevenness above 3 Hz and the operator's turns sit mostly under 1 Hz
    // (docs/cue-optimization.md); a lower cutoff twitches less and lags more.
    public float CutoffHz;
    // The time constant of the speed that shows C's lines, apart from the smoothing that turns them, so they can come
    // out sooner without swinging round more. Over the tool's segment at an even 72 Hz, the lines' summed opacity
    // followed the operator's speed best 150 to 190 ms behind at 0.2 s, 55 to 70 ms at 0.1 s and 28 ms at 0.05 s, and
    // rippled about its 0.25 s average by 12%, 16% and 21%; with each frame drawn at random from 1/67 to 1/50 s, 17%
    // at 0.2 s and 24% at 0.1 s (editor). Each replay step's own turn over its time, held until the next, rippled more
    // (28% at 0.1 s, even 72 Hz), probably because OperatorPacer carries what is left of a step into the next one and so
    // evens out the recording's uneven steps.
    public float ShowSmoothing;
    // The time constant of C's Flow, which turns the lines, and the longest still it holds through (MotionCueModel).
    public float FlowSmoothing, StillHold;
}

// The rules of one cue, without drawing, run once per rendered frame. Turns are rotation vectors: the axis times the
// angle in degrees, in view coordinates unless said otherwise. A1's eight lines are parallel and equally long and point
// where the relative turn carries the view centre, which is against the picture's flow; roll leaves it in place. While
// the speed of that shift, low-passed, is at least the threshold, they show gain times the shift added up since it got
// there. All stars turn against the head in full (MotionCueView.Place). B's also turn by gain times the operator's own
// turn, all the time, with no gate and no smoothing: in the participant's view they move by k times the operator's turn
// less the head's. C's do not, so they stay in the room; each has a line of fixed length pointing against the picture's
// flow there, turned by the smoothed flow and shown by the same flow smoothed less (or by what the head's turn leaves
// of it, see MotionCueView.PutTrails), with dashes drifting along it by gain times this frame's flow, unsmoothed, or
// by SteadyDrift: the dashes carry the motion, so the line never has to grow and start again (MotionCueView.PutTrails).
public sealed class MotionCueModel
{
    public MotionCueVariant Variant { get; private set; }
    public bool Shown { get; private set; }       // A1's lines are out
    public Vector2 Tip { get; private set; }   // A1's lines' run from dot to tip, x right and y up, in degrees
    public Quaternion StarTurn { get; private set; }   // the star sphere, turned in the star anchor's coordinates
    public Vector3 Flow { get; private set; }   // C: the operator's own turn about the view axes, smoothed, a second
    public Vector3 Pace { get; private set; }   // C: the same turn smoothed by the rule's ShowSmoothing
    public Vector3 Drift { get; private set; }   // C: gain times the operator's own turn this frame about the view axes
    // C: gain times Pace over this frame, which goes on through the stills Pace holds through, so it has no stops
    public Vector3 SteadyDrift { get; private set; }
    public Vector3 HeadPace { get; private set; }   // C: the participant's head turn about its own axes, as Pace

    private const float LongestPiece = 1f / 240f;   // the low-pass is stepped in pieces no longer than this
    private Vector2 speed, speedRate;   // the low-passed relative speed in degrees a second, and its rate of change
    // Flow's time constant, and the stills it holds through. Where the recording repeats frames the replay holds the
    // operator still for one or two whole steps (a fifth of moving frames). Smoothing them in over 0.15 s, the lines'
    // summed opacity rose and fell about its 0.25 s average by 25% of its level; held through stills up to StillHold,
    // 12% (editor, the same replayed frames). Showing lines by a speed that falls slowly instead hid the dips but left
    // lines visible while Flow turned round when the operator turned back (swings over 10 degrees a frame about 20
    // times a minute, offline). A still is a step that turns the view less than StillDeg; Flow holds from the first of
    // a row of them until a step turns again, at most the rule's StillHold, so a real stop still takes the lines away.
    // Judged by the turn shown each frame instead, a still went unnoticed while turn left over from the step before was
    // still being shown: at 50 to 67 fps the ripple was 17% against 12.5%, at an even 72 Hz 13% either way (same
    // inputs, offline). The values above are for FlowSmoothing 0.2 s and StillHold 0.17 s.
    private const float StillDeg = 0.001f;
    private bool still;   // C: the latest step was a still
    private float stillFor;   // C: seconds since the first of the latest row of stills arrived

    public static bool HasLines(MotionCueVariant variant)
    {
        return variant == MotionCueVariant.A1;
    }

    public static bool HasTrails(MotionCueVariant variant)
    {
        return variant >= MotionCueVariant.C1;
    }

    public static TrailAnchor Anchors(MotionCueVariant variant)
    {
        return HasTrails(variant) && variant != MotionCueVariant.C1 ? TrailAnchor.Cells : TrailAnchor.Stars;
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

    // The operator's turn between two world rotations, about the operator's own view axes, which are the participant's
    // view axes while the picture is shown: what moves the picture in the participant's view. Room axes differ from
    // these whenever the operator looks up, down or tilts.
    public static Vector3 ViewStep(Quaternion previous, Quaternion current)
    {
        return TurnVector(Quaternion.Inverse(previous) * current);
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
        Flow = Pace = Drift = SteadyDrift = HeadPace = Vector3.zero;
        still = false;
        stillFor = 0f;
        speed = speedRate = Vector2.zero;
    }

    // relative: the relative turn since the last frame (RelativeStep), what A1's lines show. operatorStep: the operator's
    // own turn since then about the star anchor's axes (OperatorStep), what B's stars add k of. viewStep: the same turn
    // about the operator's view axes (ViewStep), what C's lines show. headStep: the participant's head turn since then
    // about its own axes, which C's lines may be shown against. stepDeg: how far a replay step that arrived this frame
    // turned the operator's view (OperatorPacer.StepDeg), null if none arrived.
    public void Frame(float dt, Vector3 relative, Vector3 operatorStep, Vector3 viewStep, Vector3 headStep, float? stepDeg,
        MotionCueRule rule)
    {
        if (HasTrails(Variant))
        {
            Drift = viewStep * rule.Gain;
            if (stepDeg.HasValue)
            {
                bool stepStill = stepDeg.Value < StillDeg;
                if (stepStill && !still) { stillFor = 0f; }
                still = stepStill;
            }
            if (still) { stillFor += dt; }
            // The head holds through the operator's stills too, though it has none of its own: held alone, the
            // operator's speed outlasted the head's when both stopped together, and the lines shown by their difference
            // came out at the stop.
            if (dt > 0f && !(still && stillFor <= rule.StillHold))
            {
                Flow = Smoothed(Flow, viewStep / dt, dt, rule.FlowSmoothing);
                Pace = Smoothed(Pace, viewStep / dt, dt, rule.ShowSmoothing);
                HeadPace = Smoothed(HeadPace, headStep / dt, dt, rule.ShowSmoothing);
            }
            SteadyDrift = Pace * (dt * rule.Gain);
            return;
        }
        if (!HasLines(Variant))
        {
            float angle = operatorStep.magnitude;
            if (angle > 0f)
            {
                StarTurn = Quaternion.Normalize(Quaternion.AngleAxis(angle * rule.Gain, operatorStep / angle) * StarTurn);
            }
            return;
        }
        Vector2 shift = CentreShift(relative);
        if (dt > 0f) { LowPass(shift / dt, rule.CutoffHz, dt); }
        // A1 starts from its dots each time the speed gets to the threshold, adds up until it drops below, and stops at
        // the limit.
        bool above = speed.magnitude >= rule.ThresholdDegPerSec;
        Tip = above ? Vector2.ClampMagnitude((Shown ? Tip : Vector2.zero) + shift * rule.Gain, rule.LineDeg) : Vector2.zero;
        Shown = above;
    }

    // First-order smoothing toward input with the time constant seconds; none at zero.
    private static Vector3 Smoothed(Vector3 value, Vector3 input, float dt, float seconds)
    {
        return seconds > 0f ? value + (input - value) * (1f - Mathf.Exp(-dt / seconds)) : input;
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
// distance for both eyes. C's lines lie on the same sphere, at their stars' depth; they are one mesh, rebuilt each
// frame, since a UI image per line cost the canvas about 2 ms a frame with a line at every star (editor). The images
// are created once and reused.
public sealed class MotionCueView
{
    private const float PlaneZ = -2f, SmallestStar = 0.03f;
    // The star grid covers the whole sphere, turned against the head and by the cue, so no turn ever reaches an edge.
    // No star inside the clear circle; stars grow from nothing at its edge to full size StarFadeDeg further out.
    // StarsPrepared images are made up front, more than a 10 degree spacing draws (about 250); finer grids add what
    // they need.
    private const int StarsPrepared = 400, CutSteps = 12;
    private const float LeastSpacingDeg = 6f, MostSpacingDeg = 20f, NearestPlaneCos = 0.1f;
    // Trails, then lines, behind dots and stars: the trails' object is kept first among the plane's children.
    private readonly Image[] lines = new Image[8], dots = new Image[8];
    private readonly List<Image> stars = new List<Image>(StarsPrepared);
    private readonly Transform trailRoot;
    private readonly CanvasRenderer trailRenderer;
    private readonly Mesh trailMesh = new Mesh();
    private readonly List<Vector3> trailVertices = new List<Vector3>();
    private readonly List<Color32> trailColours = new List<Color32>();
    private readonly List<Vector2> trailUVs = new List<Vector2>();
    private readonly List<int> trailTriangles = new List<int>();
    // C's dashes: a raised cosine along the line, repeating every dashPeriodDeg. A dash moved more than half a period in
    // a frame can be seen moving either way (Groth 2026), so a frame's drift stops at MostDashStep of a period. Each end
    // of a line fades over the look's taperDeg, so dashes come in at one end and leave at the other gradually; a line
    // cut at the clear circle fades the same way before the cut. A line narrower than ThinnestTrailDeg, about two of the
    // headset's pixels, would break up into pixels as it moves, so when its anchor shrinks it stops narrowing there and
    // fades instead, keeping width times opacity.
    private const int DashTexels = 64;
    private readonly Texture2D dashes;
    private readonly float[] marks = new float[4];
    private float[] dashPhases;   // per anchor of trailField: how far its dashes have moved, in periods
    private int linesUsed, dotsUsed, starsUsed, trailsUsed;
    private float unitsPerTan;   // also the eye's distance from the plane in the plane's own units
    // The middle of the clear circle and of the cue's reach, CentreDownDeg below the view axis. Positions still project
    // onto the plane about the view axis; only angles from the centre are taken about this.
    private Vector3 centre = Vector3.forward;
    public float CentreDownDeg { get; set; }
    private Vector3[] starField, trailField;   // the stars, and where C's lines sit, which may be the stars
    private TrailAnchor builtAnchors;
    private float builtSpacing;
    public float DotDeg { get; set; }
    public float LineWidthDeg { get; set; }
    public float StarDeg { get; set; }
    public float StarFadeDeg { get; set; }
    public float StarOuterDeg { get; set; }
    public float TrailFadeFromDegPerSec { get; set; }
    public float TrailFadeToDegPerSec { get; set; }
    public LineLook Look { get; set; }   // the current C variant's, null for the others
    public bool TrailsByDifference { get; set; }
    public float MostDashStep { get; set; }
    public float ThinnestTrailDeg { get; set; }

    // The latitude-longitude grid at its target spacing in degrees, and where C's lines sit; rebuilt only when one of
    // them changes. Its poles each hold a star, which the star anchor keeps vertical.
    public void SetStars(float spacingDeg, TrailAnchor anchors)
    {
        float spacing = Mathf.Clamp(spacingDeg, LeastSpacingDeg, MostSpacingDeg);
        if (starField != null && spacing == builtSpacing && anchors == builtAnchors) { return; }
        builtSpacing = spacing;
        builtAnchors = anchors;
        int divisions = Mathf.RoundToInt(180f / spacing);
        starField = BuildLatLonGrid(divisions);
        switch (anchors)
        {
            case TrailAnchor.Cells: trailField = BuildCellPoints(divisions); break;
            default: trailField = starField; break;
        }
        // Spread by the golden ratio, so neighbouring lines' dashes are out of step.
        dashPhases = new float[trailField.Length];
        for (int i = 0; i < dashPhases.Length; i++) { dashPhases[i] = Mathf.Repeat(i * 0.618034f, 1f); }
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
        var trailObject = new GameObject("CueTrails", typeof(RectTransform), typeof(CanvasRenderer));
        trailObject.layer = plane.gameObject.layer;
        trailRoot = trailObject.transform;
        trailRoot.SetParent(plane, false);
        trailRoot.SetAsFirstSibling();
        trailRenderer = trailObject.GetComponent<CanvasRenderer>();
        trailRenderer.materialCount = 1;
        trailRenderer.SetMaterial(Graphic.defaultGraphicMaterial, 0);
        dashes = new Texture2D(DashTexels, 1, TextureFormat.RGBA32, false)
        {
            wrapMode = TextureWrapMode.Repeat,
            filterMode = FilterMode.Bilinear,
        };
        for (int i = 0; i < DashTexels; i++)
        {
            float alpha = 0.5f + 0.5f * Mathf.Cos(2f * Mathf.PI * (i + 0.5f) / DashTexels);
            dashes.SetPixel(i, 0, new Color(1f, 1f, 1f, alpha));
        }
        dashes.Apply();
        trailRenderer.SetTexture(dashes);
        trailMesh.MarkDynamic();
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
        ClearTrails();
        HideUnused();
        ShowTrails();
    }

    // Children are appended in this order, which keeps the trails first.
    public void MoveTo(Transform plane)
    {
        trailRoot.SetParent(plane, false);
        foreach (Image[] group in new[] { lines, dots })
        {
            foreach (Image image in group) { image.transform.SetParent(plane, false); }
        }
        foreach (Image star in stars) { star.transform.SetParent(plane, false); }
    }

    // headTurn: the participant's head rotation since the star anchor was set. centreDeg: the diameter of the cue-free
    // centre. lineDeg: A1's longest line.
    public void Draw(MotionCueModel cue, float unitsPerTan, Quaternion headTurn, float centreDeg, float lineDeg)
    {
        linesUsed = dotsUsed = starsUsed = 0;
        ClearTrails();
        this.unitsPerTan = unitsPerTan;
        float down = CentreDownDeg * Mathf.Deg2Rad;
        centre = new Vector3(0f, -Mathf.Sin(down), Mathf.Cos(down));
        if (unitsPerTan > 0f) { Place(cue, headTurn, centreDeg * 0.5f, lineDeg); }
        HideUnused();
        ShowTrails();
    }

    private void ClearTrails()
    {
        trailsUsed = 0;
        trailVertices.Clear();
        trailColours.Clear();
        trailUVs.Clear();
        trailTriangles.Clear();
    }

    private void ShowTrails()
    {
        trailMesh.Clear();
        trailMesh.SetVertices(trailVertices);
        trailMesh.SetColors(trailColours);
        trailMesh.SetUVs(0, trailUVs);
        trailMesh.SetTriangles(trailTriangles, 0);
        trailRenderer.SetMesh(trailMesh);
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

    // The centres of the cells of BuildLatLonGrid(latitudeDivisions), as far from its stars as they can be. Toward the
    // poles, where a ring's points close up, only every so many are kept, so they stay about as far apart along the ring
    // as across.
    private static Vector3[] BuildCellPoints(int latitudeDivisions)
    {
        int rings = latitudeDivisions, around = 2 * rings;
        float step = Mathf.PI / rings;
        var points = new List<Vector3>();
        for (int ring = 0; ring < rings; ring++)
        {
            float polar = (ring + 0.5f) * step, radius = Mathf.Sin(polar), height = Mathf.Cos(polar);
            int every = Mathf.Max(1, Mathf.RoundToInt(1f / radius));
            for (int i = 0; i < around; i += every)
            {
                float azimuth = (i + 0.5f) * step;
                points.Add(new Vector3(radius * Mathf.Sin(azimuth), height, radius * Mathf.Cos(azimuth)));
            }
        }
        return points.ToArray();
    }

    // No mark enters the clear circle of radius clearDeg. A1's dots sit lineDeg outside it and a line is at most lineDeg
    // long; the stars are left out inside it and C's trails stop at its edge.
    private void Place(MotionCueModel cue, Quaternion headTurn, float clearDeg, float lineDeg)
    {
        if (!MotionCueModel.HasLines(cue.Variant))
        {
            PutStars(cue, Quaternion.Inverse(headTurn) * cue.StarTurn, clearDeg);
            return;
        }
        float length = cue.Tip.magnitude, off = (clearDeg + lineDeg) * Mathf.Deg2Rad;
        Quaternion toCentre = Quaternion.FromToRotation(Vector3.forward, centre);
        for (int i = 0; i < dots.Length; i++)
        {
            float around = i * 45f * Mathf.Deg2Rad;
            Vector3 dot = toCentre
                * new Vector3(Mathf.Sin(off) * Mathf.Cos(around), Mathf.Sin(off) * Mathf.Sin(around), Mathf.Cos(off));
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
    private void PutStars(MotionCueModel cue, Quaternion turn, float clearDeg)
    {
        for (int i = 0; i < starField.Length; i++)
        {
            Vector3 d = turn * starField[i];
            float scale = Growth(d, clearDeg);
            if (scale <= SmallestStar) { continue; }
            if (starsUsed == stars.Count) { AddStar(stars[0], stars[0].transform.parent); }
            Image star = stars[starsUsed++];
            star.rectTransform.localPosition = (d - Vector3.forward) * unitsPerTan;
            star.rectTransform.localRotation = Quaternion.LookRotation(d);
            star.rectTransform.sizeDelta = Vector2.one * (StarDeg * scale * Mathf.Deg2Rad * unitsPerTan);
            star.enabled = true;
        }
        if (MotionCueModel.HasTrails(cue.Variant)) { PutTrails(cue, turn, clearDeg); }
    }

    // How large a star or line at the unit direction d is drawn: nothing inside the clear circle or too far out to be
    // seen, growing to 1 over StarFadeDeg beyond the circle's edge, all measured from centre.
    private float Growth(Vector3 d, float clearDeg)
    {
        float cos = Vector3.Dot(d, centre);
        if (cos < Mathf.Cos(StarOuterDeg * Mathf.Deg2Rad)) { return 0f; }
        float beyondDeg = Mathf.Acos(Mathf.Min(cos, 1f)) * Mathf.Rad2Deg - clearDeg;
        return beyondDeg > 0f ? MotionCueModel.EdgeScale(beyondDeg, Mathf.Max(StarFadeDeg, 0.01f)) : 0f;
    }

    // C's lines at their anchors on the star sphere, as wide as the look's widthDeg times the anchor's growth, down to
    // the thinnest PutTrail draws. Drawing them also moves their dashes on by this frame's drift, so Draw is called once
    // a frame.
    private void PutTrails(MotionCueModel cue, Quaternion turn, float clearDeg)
    {
        LineLook look = Look;
        if (look == null) { return; }
        float cosClear = Mathf.Cos(clearDeg * Mathf.Deg2Rad), period = Mathf.Max(look.dashPeriodDeg, 0.1f);
        // Lines between the stars are centred on their cell; those on the stars run from them.
        float fromDeg = builtAnchors == TrailAnchor.Cells ? -0.5f * look.lengthDeg : 0f;
        float flowDeg = cue.Flow.magnitude;
        Vector3 flowAxis = flowDeg > 0f ? cue.Flow / flowDeg : Vector3.zero;
        Vector3 driftTurn = look.steadyDrift ? cue.SteadyDrift : cue.Drift;
        float driftDeg = driftTurn.magnitude;
        Quaternion drift = driftDeg > 0f ? Quaternion.AngleAxis(driftDeg, driftTurn / driftDeg) : Quaternion.identity;
        // Flow turns a line; Pace's speed along it shows it. With TrailsByDifference only the part of the operator's
        // turn that the head's own turn does not match counts, and never more than the operator's alone: a head turning
        // with the operator hides the lines, and one turning by itself brings none out.
        Vector3 unmatched = cue.Pace - cue.HeadPace;
        float cosOuter = Mathf.Cos(StarOuterDeg * Mathf.Deg2Rad), lengthRad = look.lengthDeg * Mathf.Deg2Rad;
        for (int i = 0; i < trailField.Length; i++)
        {
            Vector3 d = turn * trailField[i];
            // A whole line only has to be in view; a cut one is drawn only from the centre's edge out, growing there.
            float scale = look.keepWhole ? (Vector3.Dot(d, centre) < cosOuter ? 0f : 1f) : Growth(d, clearDeg);
            if (scale <= SmallestStar) { continue; }
            // Which way the picture's flow here points against, how fast it goes that way, and how far this frame's
            // drift goes that way.
            Vector3 along = Vector3.Cross(flowAxis, d).normalized;   // a small turn about flowAxis carries d this way
            float speed = Vector3.Dot(Vector3.Cross(cue.Pace, d), along);
            if (TrailsByDifference) { speed = Mathf.Min(speed, Vector3.Dot(Vector3.Cross(unmatched, d), along)); }
            float step = Vector3.Dot(drift * d - d, along) * Mathf.Rad2Deg;
            dashPhases[i] = Mathf.Repeat(dashPhases[i] + Mathf.Clamp(step / period, -MostDashStep, MostDashStep), 1f);
            float shown = look.opacity
                * Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(TrailFadeFromDegPerSec, TrailFadeToDegPerSec, speed));
            if (shown <= 0f || along.sqrMagnitude <= 0.5f) { continue; }
            if (look.keepWhole)
            {
                // Nothing within the centre: the line's nearest point to the centre has to be outside it, and the line
                // comes in where the stars grow.
                float start = fromDeg * Mathf.Deg2Rad, nearestDeg = Mathf.Acos(Mathf.Min(1f,
                    HighestZ(d, along, start, start + lengthRad))) * Mathf.Rad2Deg;
                shown *= Mathf.SmoothStep(0f, 1f, (nearestDeg - clearDeg) / Mathf.Max(StarFadeDeg, 0.01f));
                if (shown <= 0f) { continue; }
            }
            PutTrail(d, along, shown, scale, dashPhases[i], period, cosClear, fromDeg, look);
        }
    }

    // A line on the great circle through the anchor d along the unit tangent along, from fromDeg on for the look's
    // lengthDeg (negative is behind the anchor), cut where it would enter the clear circle, whose edge is at the cosine
    // cosClear from the centre. The anchor is outside; only the ends are tested, which for a line of a few degrees is
    // enough. Both ends of the part drawn fade over the look's taperDeg. shown scales the opacity of the whole line, and
    // scale, its anchor's growth, the width. The dash texture runs along it moved phase periods on, so the dashes go the
    // way of along as phase grows. Sections go from the start, two vertices each, facing the eye.
    private void PutTrail(Vector3 d, Vector3 along, float shown, float scale, float phase, float period, float cosClear,
        float fromDeg, LineLook look)
    {
        float length = look.lengthDeg * Mathf.Deg2Rad, taper = Mathf.Max(look.taperDeg, 0.001f) * Mathf.Deg2Rad;
        if (length <= 0f) { return; }
        float start = fromDeg * Mathf.Deg2Rad, end = start + length;
        if (Inside(d, along, end, cosClear)) { end = CutAngle(d, along, 0f, end, cosClear); }
        if (Inside(d, along, start, cosClear)) { start = CutAngle(d, along, 0f, start, cosClear); }
        if (end <= start) { return; }
        // Cut shorter than both fades, a line reaches only part of its opacity, at its middle.
        float fade = Mathf.Min(taper, (end - start) * 0.5f);
        int count = 0;
        marks[count++] = start;
        marks[count++] = start + fade;
        if (end - fade > start + fade) { marks[count++] = end - fade; }
        marks[count++] = end;
        float widthDeg = look.widthDeg * scale, thinnest = Mathf.Max(ThinnestTrailDeg, 0.001f);
        if (widthDeg < thinnest)
        {
            shown *= widthDeg / thinnest;
            widthDeg = thinnest;
        }
        float halfWidth = widthDeg * 0.5f * Mathf.Deg2Rad * unitsPerTan;
        int first = trailVertices.Count;
        for (int j = 0; j < count; j++)
        {
            float s = marks[j];
            Vector3 p = d * Mathf.Cos(s) + along * Mathf.Sin(s), heading = along * Mathf.Cos(s) - d * Mathf.Sin(s);
            Vector3 at = (p - Vector3.forward) * unitsPerTan, side = Vector3.Cross(p, heading) * halfWidth;
            float u = s * Mathf.Rad2Deg / period - phase;
            float ramp = Mathf.Clamp01(Mathf.Min(s - start, end - s) / taper);
            var colour = new Color32(255, 255, 255, (byte)Mathf.RoundToInt(255f * Mathf.Clamp01(shown * ramp)));
            trailVertices.Add(at - side);
            trailVertices.Add(at + side);
            trailUVs.Add(new Vector2(u, 0f));
            trailUVs.Add(new Vector2(u, 1f));
            trailColours.Add(colour);
            trailColours.Add(colour);
            if (j == 0) { continue; }
            int a = first + 2 * (j - 1);
            trailTriangles.Add(a);
            trailTriangles.Add(a + 1);
            trailTriangles.Add(a + 3);
            trailTriangles.Add(a);
            trailTriangles.Add(a + 3);
            trailTriangles.Add(a + 2);
        }
        trailsUsed++;
    }

    // The highest cosine from centre, so the nearest point to it, on the great circle from d toward along between start
    // and end radians: at an end, or where the cosine dc cos s + ac sin s peaks between them.
    private float HighestZ(Vector3 d, Vector3 along, float start, float end)
    {
        float dc = Vector3.Dot(d, centre), ac = Vector3.Dot(along, centre);
        float highest = Mathf.Max(dc * Mathf.Cos(start) + ac * Mathf.Sin(start), dc * Mathf.Cos(end) + ac * Mathf.Sin(end));
        float peak = Mathf.Atan2(ac, dc);
        if (peak > start && peak < end) { highest = Mathf.Max(highest, new Vector2(dc, ac).magnitude); }
        return highest;
    }

    // Whether the point s radians along the great circle from d toward along is inside the clear circle.
    private bool Inside(Vector3 d, Vector3 along, float s, float cosClear)
    {
        return Vector3.Dot(d, centre) * Mathf.Cos(s) + Vector3.Dot(along, centre) * Mathf.Sin(s) > cosClear;
    }

    // Where the great circle from d toward along crosses the clear circle's edge between the angles outside and inside
    // (from d, either sign), by bisection; the result is on the outside.
    private float CutAngle(Vector3 d, Vector3 along, float outside, float inside, float cosClear)
    {
        for (int i = 0; i < CutSteps; i++)
        {
            float middle = (outside + inside) * 0.5f;
            if (Inside(d, along, middle, cosClear)) { inside = middle; }
            else { outside = middle; }
        }
        return outside;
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
