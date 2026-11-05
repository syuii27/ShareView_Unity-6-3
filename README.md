# ShareView

A Unity VR research platform for studying motion sickness mitigation in visual sharing, where an observer watches a task from an operator's first-person view. It implements motion-compensated points: sparse peripheral dots driven by the difference between the operator's and observer's head motion. Operator motion is recorded and replayed, with observer pose logs for analysis.

## Environment

Unity 6000.3.10f1. Mirror is in the repository; Meta XR SDK, XR Interaction Toolkit and URP resolve on first open. Experiments run as a Windows build streamed to a Quest over Quest Link.

## Setup

1. Install [Git LFS](https://git-lfs.com) and run `git lfs install` before cloning. If cloned without it, run `git lfs pull`.
2. Install that Unity version through Unity Hub and open the project.
3. Copy in the recordings; see below.
4. Optional, for agent-driven checks: [docs/unity-cli.md](docs/unity-cli.md).

## Run

Open `Assets/MirrorExamplesVR/Scenes/SceneVR-UnityDemo/SceneVR-UnityDemo.unity` and enter Play mode. For PC VR, connect Quest Link first.

- Local replay: press Local Replay in the HUD, or A on the right controller or keyboard, then B to play.
- Networked: Host on one instance, Client on another on the same LAN.

## Verify

The Console shows no compile errors. A local replay plays to the end, logs `LocalReplay: observer log saved` and writes to `ObserverLogs/`. Without recordings it logs `LocalReplay: no replay data loaded.`

## Data not in the repository

These cannot be regenerated, so back them up and copy them when moving machines.

- `Assets/RecordData/`: operator recordings, earlier ones in numbered subfolders.
- `Assets/StreamingAssets/RecordData/`: the recording read by local replay and bundled into builds.
- `ObserverLogs/`: replay logs, in the project root in the Editor and next to the executable in builds.

## Documentation

[AGENTS.md](AGENTS.md) holds the working rules. The other documents are in Chinese.

## License

All rights reserved.
