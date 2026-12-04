using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

// The star-and-line cue of mask code 15 (StarLine): stars fixed in the room on a latitude-longitude grid around the
// eye, and between them lines along the picture's flow whose dashes drift against it while the operator turns. It is
// the comparison tool's lines-between-stars variant with the values fixed below; MotionCueDebug keeps its own copy to
// try changes on. Rules and reasons: docs/motion-cue-designs.md. VRHostCameraControl calls Frame once per rendered
// frame while a replay plays.
//
// Marks are placed as directions on a sphere around the eye at DepthMetres and drawn on a plane at that distance (a
// scaled copy of the mask plane Image_Mask1), so sizes and lengths are visual angles. Angles from the centre are taken
// about a point CentreDownDeg below the view axis, the middle of what the headset shows.
public sealed class StarLineCue
{
    public const string RuleName = "StarLine";
    // Raise with any change to a value or rule here; SessionMeta logs it.
    public const int RuleVersion = 1;
    public const float DepthMetres = 0.8f;
    public const float StarSpacingDeg = 15f, StarDeg = 1f;
    // Diameter of the cue-free centre, and how far below the view axis it sits: the headset shows 44 degrees up and
    // 55 down from the axis.
    public const float CentreDeg = 50f, CentreDownDeg = 5.5f;
    // Stars grow from nothing at the centre's edge to full size StarFadeDeg beyond it; none beyond StarOuterDeg.
    public const float StarFadeDeg = 5f, StarOuterDeg = 75f;
    // Line length less one end's fade equals the dash period, so a line's brightness stays even as dashes pass.
    public const float LineLengthDeg = 10f, DashPeriodDeg = 7.5f, TaperDeg = 2.5f, LineWidthDeg = 0.5f, Opacity = 0.7f;
    // Dashes drift by Gain times the picture's flow at their line.
    public const float Gain = 1f;
    // A line shows from this flow speed at it and is full at the next (degrees a second).
    public const float ShowFromDegPerSec = 5f, ShowFullDegPerSec = 30f;
    // Time constants of the turn speed that shows the lines and of the one that points them; both hold through
    // repeated frames up to StillHold.
    public const float ShowSmoothing = 0.1f, FlowSmoothing = 0.2f, StillHold = 0.17f;
    // A frame moves dashes at most this share of a period: more than half looks like either way.
    public const float MostDashStep = 0.45f;

    private const float StillDeg = 0.001f, SmallestStar = 0.03f;
    private const int StarsPrepared = 300, DashTexels = 64;

    private readonly OperatorPacer pacer = new OperatorPacer();
    private readonly Canvas plane;
    private readonly Transform eye, near;
    private readonly List<Image> stars = new List<Image>(StarsPrepared);
    private readonly CanvasRenderer trailRenderer;
    private readonly Mesh trailMesh = new Mesh();
    private readonly List<Vector3> trailVertices = new List<Vector3>();
    private readonly List<Color32> trailColours = new List<Color32>();
    private readonly List<Vector2> trailUVs = new List<Vector2>();
    private readonly List<int> trailTriangles = new List<int>();
    private readonly Vector3[] starField, trailField;
    private readonly float[] dashPhases;   // per line: how far its dashes have moved, in periods
    private readonly float[] marks = new float[4];   // where a line's sections start and end, radians from its middle
    private readonly Vector3 centre;
    private Quaternion anchor = Quaternion.identity, prevOp;
    private bool rotationValid, still;
    private int lastIndex, starsUsed;
    private float stillFor, unitsPerTan;
    // The operator's own turn about the view axes, smoothed by FlowSmoothing (points the lines) and by ShowSmoothing
    // (shows them), a second; and Pace over this frame times Gain, which the dashes drift by.
    private Vector3 flow, pace, steadyDrift;

    // eye: the main camera. near: Image_Mask1, whose plane this cue's plane copies at DepthMetres. starPrefab: the
    // white disc with a black core that the dots use.
    public StarLineCue(Transform eye, Transform near, Image starPrefab)
    {
        this.eye = eye;
        this.near = near;
        float down = CentreDownDeg * Mathf.Deg2Rad;
        centre = new Vector3(0f, -Mathf.Sin(down), Mathf.Cos(down));
        int divisions = Mathf.RoundToInt(180f / StarSpacingDeg);
        starField = BuildLatLonGrid(divisions);
        trailField = BuildCellPoints(divisions);
        dashPhases = new float[trailField.Length];

        var planeObject = new GameObject("StarLineCuePlane", typeof(RectTransform));
        planeObject.layer = near.gameObject.layer;
        planeObject.transform.SetParent(eye, false);
        plane = planeObject.AddComponent<Canvas>();
        plane.renderMode = RenderMode.WorldSpace;
        PlacePlane();

        // The lines' mesh comes first among the plane's children, so the stars are drawn over it.
        var trailObject = new GameObject("StarLineCueLines", typeof(RectTransform), typeof(CanvasRenderer));
        trailObject.layer = planeObject.layer;
        trailObject.transform.SetParent(plane.transform, false);
        trailRenderer = trailObject.GetComponent<CanvasRenderer>();
        trailRenderer.materialCount = 1;
        trailRenderer.SetMaterial(Graphic.defaultGraphicMaterial, 0);
        // Dashes: a raised cosine along the line, repeating every DashPeriodDeg.
        var dashes = new Texture2D(DashTexels, 1, TextureFormat.RGBA32, false)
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
        for (int i = 0; i < StarsPrepared; i++) { AddStar(starPrefab); }
        Hide();
    }

    // At the start of a replay: the stars take the head's heading now as their frame and stay in the room from here
    // on, the grid's poles vertical; nothing carries over from an earlier replay.
    public void Begin(int index, Quaternion head)
    {
        anchor = Quaternion.Euler(0f, head.eulerAngles.y, 0f);
        lastIndex = index;
        rotationValid = false;
        still = false;
        stillFor = 0f;
        flow = pace = steadyDrift = Vector3.zero;
        // Spread by the golden ratio, so neighbouring lines' dashes are out of step.
        for (int i = 0; i < dashPhases.Length; i++) { dashPhases[i] = Mathf.Repeat(i * 0.618034f, 1f); }
        PlacePlane();
    }

    // index: the replay's next step, which changes when a step arrives. op: the operator's view of the latest step.
    // head: the participant's head (Sub Camera) rotation. unitsPerTan: the mask plane's units per unit of tangent at
    // the eye's distance (VRHostCameraControl.CueUnitsPerTan).
    public void Frame(int index, Quaternion op, Quaternion head, float dt, float unitsPerTan)
    {
        Vector3 viewStep = Vector3.zero;
        float? stepDeg = null;
        bool arrived = index != lastIndex;
        if (rotationValid)
        {
            Quaternion shown = pacer.Advance(op, arrived, dt);
            if (arrived) { stepDeg = pacer.StepDeg; }
            viewStep = TurnVector(Quaternion.Inverse(prevOp) * shown);
            prevOp = shown;
        }
        // The first step moves the view to the recording's start, which is no motion.
        else if (arrived)
        {
            pacer.Reset(op);
            prevOp = op;
            rotationValid = true;
        }
        lastIndex = index;
        Smooth(dt, viewStep, stepDeg);
        Draw(unitsPerTan, Quaternion.Inverse(anchor) * head);
    }

    public void Hide()
    {
        starsUsed = 0;
        ClearTrails();
        HideUnused();
        ShowTrails();
    }

    // The flow is held through steps that do not turn the view (repeated recording frames), up to StillHold, so the
    // lines do not dip at every repeat; a real stop still takes them away.
    private void Smooth(float dt, Vector3 viewStep, float? stepDeg)
    {
        if (stepDeg.HasValue)
        {
            bool stepStill = stepDeg.Value < StillDeg;
            if (stepStill && !still) { stillFor = 0f; }
            still = stepStill;
        }
        if (still) { stillFor += dt; }
        if (dt > 0f && !(still && stillFor <= StillHold))
        {
            flow = Smoothed(flow, viewStep / dt, dt, FlowSmoothing);
            pace = Smoothed(pace, viewStep / dt, dt, ShowSmoothing);
        }
        steadyDrift = pace * (dt * Gain);
    }

    private static Vector3 Smoothed(Vector3 value, Vector3 input, float dt, float seconds)
    {
        return value + (input - value) * (1f - Mathf.Exp(-dt / seconds));
    }

    // A rotation as a rotation vector in degrees, the shorter way round.
    private static Vector3 TurnVector(Quaternion q)
    {
        q = Quaternion.Normalize(q);
        Vector3 axis = new Vector3(q.x, q.y, q.z) * (q.w < 0f ? -1f : 1f);
        float length = axis.magnitude;
        if (length == 0f) { return Vector3.zero; }
        return axis * (2f * Mathf.Atan2(length, Mathf.Abs(q.w)) * Mathf.Rad2Deg / length);
    }

    // The mask plane scaled about the eye to DepthMetres, so the cue keeps its canvas position and visual angle and
    // only the disparity between the eyes changes. UI writes no depth, so draw order decides against the camera's own
    // Canvas and its panels.
    private void PlacePlane()
    {
        float nearMetres = Vector3.Dot(near.position - eye.position, eye.forward);
        if (nearMetres <= 0f) { return; }
        float scale = DepthMetres / nearMetres;
        Transform t = plane.transform;
        t.localPosition = eye.InverseTransformPoint(near.position) * scale;
        t.localRotation = Quaternion.Inverse(eye.rotation) * near.rotation;
        t.localScale = near.lossyScale * (scale / eye.lossyScale.x);
        float panelMetres = Vector3.Dot(near.parent.position - eye.position, eye.forward);
        plane.sortingOrder = DepthMetres < panelMetres ? 1 : -1;
    }

    // headTurn: the head's rotation since the anchor was set; the stars turn against it in full.
    private void Draw(float unitsPerTan, Quaternion headTurn)
    {
        starsUsed = 0;
        ClearTrails();
        this.unitsPerTan = unitsPerTan;
        if (unitsPerTan > 0f)
        {
            Quaternion turn = Quaternion.Inverse(headTurn);
            float clearDeg = CentreDeg * 0.5f;
            PutStars(turn, clearDeg);
            PutLines(turn, clearDeg);
        }
        HideUnused();
        ShowTrails();
    }

    // Each star sits at its direction on the sphere, which in the plane's coordinates has the eye at
    // (0, 0, -unitsPerTan), and faces the eye.
    private void PutStars(Quaternion turn, float clearDeg)
    {
        for (int i = 0; i < starField.Length; i++)
        {
            Vector3 d = turn * starField[i];
            float scale = Growth(d, clearDeg);
            if (scale <= SmallestStar) { continue; }
            if (starsUsed == stars.Count) { AddStar(stars[0]); }
            Image star = stars[starsUsed++];
            star.rectTransform.localPosition = (d - Vector3.forward) * unitsPerTan;
            star.rectTransform.localRotation = Quaternion.LookRotation(d);
            star.rectTransform.sizeDelta = Vector2.one * (StarDeg * scale * Mathf.Deg2Rad * unitsPerTan);
            star.enabled = true;
        }
    }

    // How large a star at the unit direction d is drawn: nothing inside the clear circle or beyond StarOuterDeg,
    // growing to 1 over StarFadeDeg beyond the circle's edge.
    private float Growth(Vector3 d, float clearDeg)
    {
        float cos = Vector3.Dot(d, centre);
        if (cos < Mathf.Cos(StarOuterDeg * Mathf.Deg2Rad)) { return 0f; }
        float beyondDeg = Mathf.Acos(Mathf.Min(cos, 1f)) * Mathf.Rad2Deg - clearDeg;
        if (beyondDeg <= 0f) { return 0f; }
        float x = 1f - Mathf.Clamp01(beyondDeg / StarFadeDeg);
        return 1f - x * x;
    }

    // A line at each cell centre, along the flow there, shown by the flow's speed along it. Drawing also moves the
    // dashes on by this frame's drift, so Draw runs once a frame. A line any part of which would enter the clear circle
    // is not drawn; one whose nearest point is within StarFadeDeg of the circle's edge fades in by opacity.
    private void PutLines(Quaternion turn, float clearDeg)
    {
        float flowDeg = flow.magnitude;
        Vector3 flowAxis = flowDeg > 0f ? flow / flowDeg : Vector3.zero;
        float driftDeg = steadyDrift.magnitude;
        Quaternion drift = driftDeg > 0f ? Quaternion.AngleAxis(driftDeg, steadyDrift / driftDeg) : Quaternion.identity;
        float cosOuter = Mathf.Cos(StarOuterDeg * Mathf.Deg2Rad);
        float start = -0.5f * LineLengthDeg * Mathf.Deg2Rad, end = start + LineLengthDeg * Mathf.Deg2Rad;
        for (int i = 0; i < trailField.Length; i++)
        {
            Vector3 d = turn * trailField[i];
            if (Vector3.Dot(d, centre) < cosOuter) { continue; }
            Vector3 along = Vector3.Cross(flowAxis, d).normalized;   // a small turn about flowAxis carries d this way
            float speed = Vector3.Dot(Vector3.Cross(pace, d), along);
            float step = Vector3.Dot(drift * d - d, along) * Mathf.Rad2Deg;
            dashPhases[i] = Mathf.Repeat(dashPhases[i] + Mathf.Clamp(step / DashPeriodDeg, -MostDashStep, MostDashStep), 1f);
            float shown = Opacity * Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(ShowFromDegPerSec, ShowFullDegPerSec, speed));
            if (shown <= 0f || along.sqrMagnitude <= 0.5f) { continue; }
            float nearestDeg = Mathf.Acos(Mathf.Min(1f, HighestCos(d, along, start, end))) * Mathf.Rad2Deg;
            shown *= Mathf.SmoothStep(0f, 1f, (nearestDeg - clearDeg) / StarFadeDeg);
            if (shown <= 0f) { continue; }
            PutLine(d, along, shown, dashPhases[i], start, end);
        }
    }

    // A line on the great circle through d along the unit tangent along, from start to end radians, both ends fading
    // over TaperDeg; shown scales its opacity. The dash texture runs along it moved phase periods on, so the dashes go
    // the way of along as phase grows. Sections go from the start, two vertices each, facing the eye.
    private void PutLine(Vector3 d, Vector3 along, float shown, float phase, float start, float end)
    {
        float taper = TaperDeg * Mathf.Deg2Rad;
        float fade = Mathf.Min(taper, (end - start) * 0.5f);
        int count = 0;
        marks[count++] = start;
        marks[count++] = start + fade;
        if (end - fade > start + fade) { marks[count++] = end - fade; }
        marks[count++] = end;
        float halfWidth = LineWidthDeg * 0.5f * Mathf.Deg2Rad * unitsPerTan;
        int first = trailVertices.Count;
        for (int j = 0; j < count; j++)
        {
            float s = marks[j];
            Vector3 p = d * Mathf.Cos(s) + along * Mathf.Sin(s), heading = along * Mathf.Cos(s) - d * Mathf.Sin(s);
            Vector3 at = (p - Vector3.forward) * unitsPerTan, side = Vector3.Cross(p, heading) * halfWidth;
            float u = s * Mathf.Rad2Deg / DashPeriodDeg - phase;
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
    }

    // The highest cosine from centre, so the nearest point to it, on the great circle from d toward along between start
    // and end radians: at an end, or where the cosine dc cos s + ac sin s peaks between them.
    private float HighestCos(Vector3 d, Vector3 along, float start, float end)
    {
        float dc = Vector3.Dot(d, centre), ac = Vector3.Dot(along, centre);
        float highest = Mathf.Max(dc * Mathf.Cos(start) + ac * Mathf.Sin(start), dc * Mathf.Cos(end) + ac * Mathf.Sin(end));
        float peak = Mathf.Atan2(ac, dc);
        if (peak > start && peak < end) { highest = Mathf.Max(highest, new Vector2(dc, ac).magnitude); }
        return highest;
    }

    private void AddStar(Image prefab)
    {
        Image star = Object.Instantiate(prefab);
        star.transform.SetParent(plane.transform, false);
        star.raycastTarget = false;
        star.enabled = false;
        stars.Add(star);
    }

    private void ClearTrails()
    {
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

    private void HideUnused()
    {
        for (int i = starsUsed; i < stars.Count; i++) { stars[i].enabled = false; }
    }

    // Two poles and rings at equal steps of latitude, each with twice as many stars as there are steps, meridians
    // aligned. The poles each hold a star, which the anchor keeps vertical.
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

    // The centres of the grid's cells, as far from its stars as they can be. Toward the poles, where a ring's points
    // close up, only every so many are kept, so they stay about as far apart along the ring as across.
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
}
