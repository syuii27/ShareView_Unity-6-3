using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEngine;
using UnityEngine.XR;

// One row per rendered frame of a local replay, saved beside the observer logs as FrameLog_<suffix>.csv with the
// suffix of its SessionMeta. Rows hold the frame's start time, the recorded frame shown, the participant's head
// rotation on the same basis as PaRot, the head position in tracking space and, when FrameTimingManager has them,
// the frame's CPU and GPU times. The runtime's dropped-frame count is not readable here (the XR stats read 0 on
// PC Link); it comes from the Oculus Debug Tool's telemetry, whose times are on the same QueryPerformanceCounter
// clock as the qpcSec column. Buffers are sized at Begin and the file is written only at Save, so logging adds no
// allocation or disk access while frames are timed.
public sealed class FrameLog
{
    // Launching with -noFrameLog turns it off, to check what logging itself costs.
    public static bool Enabled = Array.IndexOf(Environment.GetCommandLineArgs(), "-noFrameLog") < 0;

    private struct Row
    {
        public double time;
        public long ticks;
        public int frame, shown;
        public Quaternion head;
        public Vector3 headPos;
        public bool hasPos;
    }

    private struct Timing
    {
        public ulong start;
        public double main, render, gpu;
    }

    // FrameTimingManager and the Oculus runtime's telemetry stamp frames with QueryPerformanceCounter. Mono's
    // Stopwatch ran on another base here (685 s apart), so the counter is read directly.
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
    [System.Runtime.InteropServices.DllImport("kernel32.dll")]
    private static extern bool QueryPerformanceCounter(out long count);
    [System.Runtime.InteropServices.DllImport("kernel32.dll")]
    private static extern bool QueryPerformanceFrequency(out long frequency);
    private static long Ticks() { QueryPerformanceCounter(out long c); return c; }
    private static long TicksPerSecond() { QueryPerformanceFrequency(out long f); return f; }
#else
    private static long Ticks() { return Stopwatch.GetTimestamp(); }
    private static long TicksPerSecond() { return Stopwatch.Frequency; }
#endif

    private static readonly IComparer<Timing> ByStart = Comparer<Timing>.Create((a, b) => a.start.CompareTo(b.start));
    private Row[] rows = new Row[0];
    private Timing[] timings = new Timing[0];
    private readonly FrameTiming[] latest = new FrameTiming[4];
    private int rowCount, timingCount, shown;
    private ulong lastTimingStart;
    private bool truncated;
    // The eye textures can be rebuilt during a run with a different render scale applied, so both ends are kept.
    private string eyeTextureAtBegin;

    public void Begin(int maxFrames)
    {
        if (!Enabled) { return; }
        if (rows.Length < maxFrames) { rows = new Row[maxFrames]; timings = new Timing[maxFrames]; }
        rowCount = timingCount = 0;
        shown = -1;
        lastTimingStart = 0;
        truncated = false;
        eyeTextureAtBegin = EyeTexture();
    }

    private static string EyeTexture() { return XRSettings.eyeTextureWidth + "x" + XRSettings.eyeTextureHeight; }

    // The recorded frame that the replay shows from this frame on.
    public void Step(int recordedFrame) { shown = recordedFrame; }

    // Called once per rendered frame after the replay has taken its step.
    public void Frame(Quaternion head)
    {
        if (!Enabled) { return; }
        if (rowCount == rows.Length) { truncated = true; return; }
        Vector3 pos;
        bool hasPos = InputDevices.GetDeviceAtXRNode(XRNode.Head).TryGetFeatureValue(CommonUsages.devicePosition, out pos);
        rows[rowCount++] = new Row
        {
            time = Time.unscaledTimeAsDouble, ticks = Ticks(), frame = Time.frameCount,
            shown = shown, head = head, headPos = pos, hasPos = hasPos
        };
        CollectTimings();
    }

    // FrameTimingManager reports a frame some frames late, so new results are kept with their own start time and
    // matched to rows at Save.
    private void CollectTimings()
    {
        if (!FrameTimingManager.IsFeatureEnabled()) { return; }
        FrameTimingManager.CaptureFrameTimings();
        uint n = FrameTimingManager.GetLatestTimings((uint)latest.Length, latest);
        int first = timingCount;
        ulong newest = lastTimingStart;
        for (int i = 0; i < n && timingCount < timings.Length; i++)
        {
            if (latest[i].frameStartTimestamp <= lastTimingStart) { continue; }
            timings[timingCount++] = new Timing
            {
                start = latest[i].frameStartTimestamp, main = latest[i].cpuMainThreadFrameTime,
                render = latest[i].cpuRenderThreadFrameTime, gpu = latest[i].gpuFrameTime
            };
            if (latest[i].frameStartTimestamp > newest) { newest = latest[i].frameStartTimestamp; }
        }
        lastTimingStart = newest;
        if (timingCount - first > 1) { Array.Sort(timings, first, timingCount - first, ByStart); }
    }

    public void Save(string path)
    {
        if (!Enabled) { return; }
        try
        {
            // A row is sampled after its frame starts and before the next one does, so a timing joins the first row
            // sampled after its start. The first row is left out: frames from before Begin also fall before it.
            long perSecond = TicksPerSecond();
            bool sameClock = FrameTimingManager.GetCpuTimerFrequency() == (ulong)perSecond;
            var timingOfRow = new int[rowCount];
            for (int r = 0; r < rowCount; r++) { timingOfRow[r] = -1; }
            if (sameClock)
            {
                int r = 0;
                for (int t = 0; t < timingCount; t++)
                {
                    while (r < rowCount && rows[r].ticks <= (long)timings[t].start) { r++; }
                    if (r > 0 && r < rowCount) { timingOfRow[r] = t; }
                }
            }

            var inv = CultureInfo.InvariantCulture;
            var sb = new StringBuilder(rowCount * 120 + 1024);
            float refresh = RefreshRate();
            AppendSummary(sb, refresh, timingOfRow, sameClock);
            sb.Append("time,qpcSec,frame,shown,qx,qy,qz,qw,px,py,pz,cpuMainMs,cpuRenderMs,gpuMs\n");
            for (int r = 0; r < rowCount; r++)
            {
                Row row = rows[r];
                sb.Append(row.time.ToString("F6", inv)).Append(',').Append(((double)row.ticks / perSecond).ToString("F6", inv));
                sb.Append(',').Append(row.frame).Append(',').Append(row.shown);
                sb.Append(',').Append(row.head.x.ToString("G9", inv)).Append(',').Append(row.head.y.ToString("G9", inv));
                sb.Append(',').Append(row.head.z.ToString("G9", inv)).Append(',').Append(row.head.w.ToString("G9", inv));
                if (row.hasPos)
                {
                    sb.Append(',').Append(row.headPos.x.ToString("G9", inv)).Append(',').Append(row.headPos.y.ToString("G9", inv));
                    sb.Append(',').Append(row.headPos.z.ToString("G9", inv));
                }
                else { sb.Append(",,,"); }
                int t = timingOfRow[r];
                if (t >= 0)
                {
                    sb.Append(',').Append(timings[t].main.ToString("F3", inv)).Append(',').Append(timings[t].render.ToString("F3", inv));
                    sb.Append(',').Append(timings[t].gpu.ToString("F3", inv));
                }
                else { sb.Append(",,,"); }
                sb.Append('\n');
            }
            File.WriteAllText(path, sb.ToString());
        }
        catch (Exception e)
        {
            UnityEngine.Debug.LogError("LocalReplay: failed to save frame log: " + e.Message);
        }
    }

    // Header lines start with '#'. A late frame is one whose interval to the next exceeds 1.5 refresh periods; it
    // sees only what the app measured, not frames the compositor dropped on its own.
    private void AppendSummary(StringBuilder sb, float refresh, int[] timingOfRow, bool sameClock)
    {
        var inv = CultureInfo.InvariantCulture;
        int late = 0;
        double maxInterval = 0;
        for (int r = 1; r < rowCount; r++)
        {
            double dt = rows[r].time - rows[r - 1].time;
            if (dt > maxInterval) { maxInterval = dt; }
            if (refresh > 0f && dt > 1.5 / refresh) { late++; }
        }
        // Rendered frames per replay step. The step taken in the frame that saves the log has no rows.
        var perStep = new SortedDictionary<int, int>();
        int run = 0, steps = 0;
        for (int r = 0; r < rowCount; r++)
        {
            run++;
            if (r + 1 < rowCount && rows[r + 1].shown == rows[r].shown) { continue; }
            if (rows[r].shown >= 0) { perStep.TryGetValue(run, out int c); perStep[run] = c + 1; steps++; }
            run = 0;
        }
        var gpu = new List<double>();
        for (int r = 0; r < rowCount; r++) { if (timingOfRow[r] >= 0) { gpu.Add(timings[timingOfRow[r]].gpu); } }
        gpu.Sort();

        sb.Append("# refreshHz=").Append(refresh.ToString("G6", inv)).Append('\n');
        sb.Append("# eyeTextureAtBegin=").Append(eyeTextureAtBegin).Append(" atSave=").Append(EyeTexture()).Append('\n');
        sb.Append("# frameTimingStats=").Append(FrameTimingManager.IsFeatureEnabled()).Append(" sameClock=").Append(sameClock).Append('\n');
        sb.Append("# frames=").Append(rowCount).Append(" truncated=").Append(truncated).Append('\n');
        sb.Append("# lateFrames=").Append(late).Append(" maxIntervalMs=").Append((maxInterval * 1000.0).ToString("F2", inv)).Append('\n');
        sb.Append("# steps=").Append(steps).Append(" framesPerStep=");
        bool firstEntry = true;
        foreach (var kv in perStep)
        {
            if (!firstEntry) { sb.Append(';'); }
            sb.Append(kv.Key).Append(':').Append(kv.Value);
            firstEntry = false;
        }
        sb.Append('\n');
        if (gpu.Count > 0)
        {
            sb.Append("# gpuMsMedian=").Append(gpu[gpu.Count / 2].ToString("F3", inv));
            sb.Append(" gpuMsP99=").Append(gpu[Math.Min(gpu.Count - 1, (int)(gpu.Count * 0.99))].ToString("F3", inv));
            sb.Append(" gpuSamples=").Append(gpu.Count).Append('\n');
        }
    }

    // The running XR display's refresh rate in Hz, 0 without one.
    public static float RefreshRate()
    {
        var displays = new List<XRDisplaySubsystem>();
        SubsystemManager.GetSubsystems(displays);
        foreach (var d in displays)
        {
            if (d.running && d.TryGetDisplayRefreshRate(out float rate)) { return rate; }
        }
        return 0f;
    }
}
