# TwinSight Quest setup

1. Let Unity finish resolving packages and compiling scripts.
2. Switch the build platform to Android.
3. Run `TwinSight > Configure Quest OpenXR`.
4. Open `Project Settings > XR Plug-in Management > Project Validation`, select Android, and apply `Fix All` where applicable.
5. Under Android OpenXR features, confirm Hand Tracking, Meta Hand Tracking Aim, Oculus Touch Controller Profile, and Meta/Oculus Quest support are enabled.
6. Open the generated `Assets/TwinSight/Scenes/BulankotronLab.unity` scene and build the ARM64 APK.

Runtime controls:

- Left thumbstick: move.
- Right thumbstick: turn.
- Thumb + index pinch beside a part: grab/operate; separate fingers: release.
- Hold left thumb + middle fingertip for 0.6 seconds: start voice recording. Repeat to stop, transcribe, and ask the AI.
- Left controller X button: alternate voice toggle.
- Editor V key: desktop microphone test.

The Groq API key stays in the Cloudflare Worker. The APK calls `https://twinsight-groq-proxy.vrsimsheet.workers.dev`; never add the key to Unity.
