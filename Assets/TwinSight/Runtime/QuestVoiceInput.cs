using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.InputSystem;

namespace TwinSight
{
    public sealed class QuestVoiceInput : MonoBehaviour
    {
        public GroqAssistantController assistant;
        public int sampleRate = 16000;
        public int maximumSeconds = 15;
        [Tooltip("Prefer Vercel gateway /transcribe (Sarvam saaras:v4 / Whisper with auto language detect) before Android SpeechRecognizer.")]
        public bool preferGatewayTranscribe = true;
        [Tooltip("Use Meta Quest / Android inbuilt SpeechRecognizer as fallback when gateway /transcribe is unavailable.")]
        public bool preferNativeQuestStt = true;
        [Tooltip("BCP-47 language tag passed to inbuilt SpeechRecognizer fallback.")]
        public string languageTag = "en-US";

        AudioClip recording;
        bool recordingNow;
        bool waitingForPermission;
        int recordingGeneration;
        float lastNativeFinishTime = -10f;
        public bool IsRecording => recordingNow;
        public bool IsNativeSttAvailable { get; private set; }
        public bool IsVoiceAvailable => IsNativeSttAvailable || (assistant && assistant.TranscribeAvailable);
        public string DiagLastMicStatus { get; private set; } = "";

        readonly Queue<Action> mainThreadQueue = new Queue<Action>();

#if UNITY_ANDROID && !UNITY_EDITOR
        AndroidJavaObject activity;
        AndroidJavaObject speechRecognizer;
        NativeRecognitionListener recognitionListener;
        bool usingNativeSession;

        sealed class NativeRecognitionListener : AndroidJavaProxy
        {
            readonly QuestVoiceInput owner;
            public NativeRecognitionListener(QuestVoiceInput target) : base("android.speech.RecognitionListener") { owner = target; }

            public void onReadyForSpeech(AndroidJavaObject bundle)
            {
                owner.EnqueueMainThread(() => owner.HandleNativeReady());
            }

            public void onBeginningOfSpeech()
            {
                owner.EnqueueMainThread(() =>
                {
                    if (owner.recordingNow && owner.assistant)
                        owner.assistant.SetStatus("LISTENING — SPEAKING…");
                });
            }

            public void onRmsChanged(float rmsdB) { }
            public void onBufferReceived(sbyte[] buffer) { }

            public void onEndOfSpeech()
            {
                owner.EnqueueMainThread(() =>
                {
                    if (owner.recordingNow && owner.assistant)
                        owner.assistant.SetStatus("AI · RECOGNIZING SPEECH…");
                });
            }

            public void onError(int error)
            {
                owner.EnqueueMainThread(() => owner.HandleNativeError(error));
            }

            public void onResults(AndroidJavaObject results)
            {
                string text = ExtractFirstTranscript(results);
                owner.EnqueueMainThread(() => owner.HandleNativeResult(text));
            }

            public void onPartialResults(AndroidJavaObject partialResults)
            {
                string partial = ExtractFirstTranscript(partialResults);
                if (!string.IsNullOrEmpty(partial))
                    owner.EnqueueMainThread(() => owner.HandleNativePartial(partial));
            }

            public void onEvent(int eventType, AndroidJavaObject bundle) { }

            static string ExtractFirstTranscript(AndroidJavaObject bundle)
            {
                if (bundle == null) return "";
                try
                {
                    using (var srClass = new AndroidJavaClass("android.speech.SpeechRecognizer"))
                    {
                        string key = srClass.GetStatic<string>("RESULTS_RECOGNITION");
                        using (var list = bundle.Call<AndroidJavaObject>("getStringArrayList", key))
                        {
                            if (list == null) return "";
                            int count = list.Call<int>("size");
                            if (count <= 0) return "";
                            return (list.Call<string>("get", 0) ?? "").Trim();
                        }
                    }
                }
                catch (Exception ex)
                {
                    Debug.LogWarning("[IXR-DIAG][VOICE] Failed reading SpeechRecognizer bundle: " + ex.Message);
                    return "";
                }
            }
        }
#endif

        void Awake()
        {
            if (!assistant) assistant = FindObjectOfType<GroqAssistantController>();
            ProbeNativeSttAvailability();
        }

        void ProbeNativeSttAvailability()
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            try
            {
                using (var unityPlayer = new AndroidJavaClass("com.unity3d.player.UnityPlayer"))
                    activity = unityPlayer.GetStatic<AndroidJavaObject>("currentActivity");
                if (activity != null && preferNativeQuestStt)
                {
                    using (var srClass = new AndroidJavaClass("android.speech.SpeechRecognizer"))
                        IsNativeSttAvailable = srClass.CallStatic<bool>("isRecognitionAvailable", activity);
                }
                DiagLastMicStatus = IsNativeSttAvailable
                    ? "Quest inbuilt SpeechRecognizer available"
                    : "Quest SpeechRecognizer unavailable (will use /transcribe if enabled)";
                Debug.Log("[IXR-DIAG][VOICE] Native Quest SpeechRecognizer available=" + IsNativeSttAvailable);
            }
            catch (Exception ex)
            {
                IsNativeSttAvailable = false;
                DiagLastMicStatus = "Native STT probe failed: " + ex.Message;
                Debug.LogWarning("[IXR-DIAG][VOICE] Native STT probe exception: " + ex.Message);
            }
#else
            IsNativeSttAvailable = false;
#endif
        }

        void EnqueueMainThread(Action action)
        {
            lock (mainThreadQueue) mainThreadQueue.Enqueue(action);
        }

        void DrainMainThreadQueue()
        {
            while (true)
            {
                Action next = null;
                lock (mainThreadQueue)
                {
                    if (mainThreadQueue.Count == 0) break;
                    next = mainThreadQueue.Dequeue();
                }
                next?.Invoke();
            }
        }

        void Update()
        {
            DrainMainThreadQueue();

            if (Keyboard.current != null && Keyboard.current.vKey.wasPressedThisFrame)
            {
                Debug.Log("[IXR-DIAG][VOICE] V key detected (recordingNow=" + recordingNow + ", waitingForPermission=" + waitingForPermission + ", nativeStt=" + IsNativeSttAvailable + ", micCount=" + Microphone.devices.Length + ")");
                ToggleRecording();
            }
            if (recordingNow && recording && Microphone.GetPosition(null) >= recording.samples - 128) StopAndSubmit();
        }

        public void ToggleRecording()
        {
            string[] devs = Microphone.devices;
            Debug.Log("[IXR-DIAG][VOICE] ToggleRecording called. nativeStt=" + IsNativeSttAvailable + ", mics=" + devs.Length);

            if (!IsVoiceAvailable)
            {
                DiagLastMicStatus = "Voice disabled (no native Quest STT and health transcribe=false)";
                Debug.LogWarning("[IXR-DIAG][VOICE] Blocked: IsVoiceAvailable == false");
                if (assistant) assistant.SetStatus("AI · VOICE DISABLED (no Quest STT or /transcribe) — use text or presets");
                return;
            }

            if (waitingForPermission) return;

            if (!recordingNow && Time.unscaledTime - lastNativeFinishTime < 0.8f)
            {
                Debug.Log("[IXR-DIAG][VOICE] Ignoring toggle bounce right after SpeechRecognizer finished.");
                return;
            }

            if (recordingNow)
            {
#if UNITY_ANDROID && !UNITY_EDITOR
                if (usingNativeSession)
                {
                    StopNativeListening();
                    return;
                }
#endif
                StopAndSubmit();
            }
            else
            {
                StartCoroutine(BeginRecording(++recordingGeneration));
            }
        }

        IEnumerator BeginRecording(int gen)
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            if (!UnityEngine.Android.Permission.HasUserAuthorizedPermission(UnityEngine.Android.Permission.Microphone))
            {
                waitingForPermission = true;
                UnityEngine.Android.Permission.RequestUserPermission(UnityEngine.Android.Permission.Microphone);
                float timeout = Time.realtimeSinceStartup + 12f;
                while (!UnityEngine.Android.Permission.HasUserAuthorizedPermission(UnityEngine.Android.Permission.Microphone) && Time.realtimeSinceStartup < timeout) yield return null;
                waitingForPermission = false;
                if (gen != recordingGeneration) yield break;
                if (!UnityEngine.Android.Permission.HasUserAuthorizedPermission(UnityEngine.Android.Permission.Microphone))
                {
                    DiagLastMicStatus = "Microphone permission denied";
                    if (assistant) assistant.SetStatus("AI · MICROPHONE PERMISSION REQUIRED");
                    yield break;
                }
            }

            bool canUseGateway = preferGatewayTranscribe && assistant && assistant.TranscribeAvailable;
            if (!canUseGateway && preferNativeQuestStt && IsNativeSttAvailable)
            {
                StartNativeListening();
                yield break;
            }
#else
            yield return null;
#endif
            if (gen != recordingGeneration) yield break;
            if (!assistant || !assistant.TranscribeAvailable)
            {
                DiagLastMicStatus = "No native STT and /transcribe disabled";
                if (assistant) assistant.SetStatus("AI · VOICE DISABLED — use text or presets");
                yield break;
            }
            if (Microphone.devices.Length == 0)
            {
                DiagLastMicStatus = "No microphone devices found";
                Debug.LogWarning("[IXR-DIAG][VOICE] Microphone.devices is empty — cannot record.");
                if (assistant) assistant.SetStatus("AI · NO MICROPHONE FOUND");
                yield break;
            }
            string activeDev = Microphone.devices[0];
            recording = Microphone.Start(null, false, maximumSeconds, sampleRate);
            recordingNow = recording != null;
            DiagLastMicStatus = recordingNow ? ("Recording started on '" + activeDev + "' (" + sampleRate + " Hz)") : "Microphone.Start returned null";
            Debug.Log("[IXR-DIAG][VOICE] Recording start: success=" + recordingNow + " device='" + activeDev + "' sampleRate=" + sampleRate);
            if (recordingNow && assistant) assistant.StopSpeech();
            bool isXr = UnityEngine.XR.XRSettings.enabled;
            if (assistant) assistant.SetStatus(recordingNow
                ? (isXr ? "LISTENING — PRESS X AGAIN TO SEND" : "LISTENING — PRESS V AGAIN TO SEND")
                : "AI · MICROPHONE COULD NOT START");
        }

#if UNITY_ANDROID && !UNITY_EDITOR
        void StartNativeListening()
        {
            if (activity == null)
            {
                DiagLastMicStatus = "No Android activity for SpeechRecognizer";
                if (assistant) assistant.SetStatus("AI · VOICE UNAVAILABLE");
                return;
            }

            usingNativeSession = true;
            recordingNow = true;
            if (assistant)
            {
                assistant.StopSpeech();
                assistant.SetStatus("LISTENING — SPEAK NOW (X or pinch to finish)");
            }
            DiagLastMicStatus = "Starting Quest inbuilt SpeechRecognizer (" + languageTag + ")";
            Debug.Log("[IXR-DIAG][VOICE] " + DiagLastMicStatus);

            activity.Call("runOnUiThread", new AndroidJavaRunnable(() =>
            {
                try
                {
                    if (speechRecognizer == null)
                    {
                        using (var srClass = new AndroidJavaClass("android.speech.SpeechRecognizer"))
                            speechRecognizer = srClass.CallStatic<AndroidJavaObject>("createSpeechRecognizer", activity);
                        recognitionListener = new NativeRecognitionListener(this);
                        speechRecognizer.Call("setRecognitionListener", recognitionListener);
                    }
                    else
                    {
                        // Clear any stalled session before starting a fresh listen.
                        try { speechRecognizer.Call("cancel"); } catch { }
                    }

                    using (var riClass = new AndroidJavaClass("android.speech.RecognizerIntent"))
                    using (var intent = new AndroidJavaObject("android.content.Intent", riClass.GetStatic<string>("ACTION_RECOGNIZE_SPEECH")))
                    {
                        intent.Call<AndroidJavaObject>("putExtra", riClass.GetStatic<string>("EXTRA_LANGUAGE_MODEL"), riClass.GetStatic<string>("LANGUAGE_MODEL_FREE_FORM"));
                        intent.Call<AndroidJavaObject>("putExtra", riClass.GetStatic<string>("EXTRA_LANGUAGE"), string.IsNullOrWhiteSpace(languageTag) ? "en-US" : languageTag.Trim());
                        intent.Call<AndroidJavaObject>("putExtra", riClass.GetStatic<string>("EXTRA_PARTIAL_RESULTS"), true);
                        intent.Call<AndroidJavaObject>("putExtra", riClass.GetStatic<string>("EXTRA_MAX_RESULTS"), 1);
                        speechRecognizer.Call("startListening", intent);
                    }
                }
                catch (Exception ex)
                {
                    EnqueueMainThread(() =>
                    {
                        recordingNow = false;
                        usingNativeSession = false;
                        IsNativeSttAvailable = false;
                        DiagLastMicStatus = "Native STT start failed: " + ex.Message;
                        Debug.LogWarning("[IXR-DIAG][VOICE] " + DiagLastMicStatus);
                        if (assistant && assistant.TranscribeAvailable)
                        {
                            StartCoroutine(BeginRecording(++recordingGeneration));
                            return;
                        }
                        if (assistant) assistant.SetStatus("AI · QUEST STT FAILED TO START");
                    });
                }
            }));
        }

        void StopNativeListening()
        {
            if (activity == null || speechRecognizer == null)
            {
                recordingNow = false;
                usingNativeSession = false;
                return;
            }
            if (assistant) assistant.SetStatus("AI · PROCESSING SPEECH…");
            activity.Call("runOnUiThread", new AndroidJavaRunnable(() =>
            {
                try { speechRecognizer.Call("stopListening"); }
                catch (Exception ex) { Debug.LogWarning("[IXR-DIAG][VOICE] stopListening exception: " + ex.Message); }
            }));
        }

        void HandleNativeReady()
        {
            if (!recordingNow) return;
            DiagLastMicStatus = "Quest SpeechRecognizer ready";
            Debug.Log("[IXR-DIAG][VOICE] " + DiagLastMicStatus);
        }

        void HandleNativePartial(string partial)
        {
            if (!recordingNow || !assistant || !assistant.transcriptText) return;
            assistant.transcriptText.text = "YOU (listening)\n" + partial;
        }

        void HandleNativeResult(string text)
        {
            recordingNow = false;
            usingNativeSession = false;
            lastNativeFinishTime = Time.unscaledTime;
            if (string.IsNullOrWhiteSpace(text))
            {
                DiagLastMicStatus = "Native STT returned empty transcript";
                Debug.LogWarning("[IXR-DIAG][VOICE] " + DiagLastMicStatus);
                if (assistant) assistant.SetStatus("AI · NO SPEECH RECOGNIZED — TRY AGAIN");
                return;
            }
            DiagLastMicStatus = "Native STT recognized (" + text.Length + " chars)";
            Debug.Log("[IXR-DIAG][VOICE] Native STT recognized: '" + text + "'");
            if (assistant) assistant.SubmitWords(text);
        }

        void HandleNativeError(int error)
        {
            recordingNow = false;
            usingNativeSession = false;
            lastNativeFinishTime = Time.unscaledTime;
            string reason = DescribeSpeechError(error);
            DiagLastMicStatus = "Native STT error " + error + " (" + reason + ")";
            Debug.LogWarning("[IXR-DIAG][VOICE] " + DiagLastMicStatus);
            // If Horizon OS blocks or times out Meta's cloud SpeechRecognizer service,
            // disable native STT for this session so Whisper /transcribe takes over cleanly.
            if (error == 1 || error == 2 || error == 4 || error == 5 || error == 10 || error == 11)
            {
                IsNativeSttAvailable = false;
                if (assistant && assistant.TranscribeAvailable)
                {
                    if (error == 1 || error == 2)
                    {
                        assistant.SetStatus("QUEST STT TIMED OUT — PRESS X AGAIN FOR WHISPER VOICE");
                        return;
                    }
                    StartCoroutine(BeginRecording(++recordingGeneration));
                    return;
                }
            }
            if (assistant) assistant.SetStatus("AI · VOICE: " + reason.ToUpperInvariant());
        }

        static string DescribeSpeechError(int error)
        {
            switch (error)
            {
                case 1: return "network timeout";
                case 2: return "network error";
                case 3: return "audio recording error";
                case 4: return "speech server error";
                case 5: return "client error";
                case 6: return "no speech heard (timeout)";
                case 7: return "didn't catch that (try again)";
                case 8: return "recognizer busy";
                case 9: return "microphone permission required";
                case 12: return "language not supported";
                case 13: return "language unavailable";
                default: return "speech error " + error;
            }
        }
#endif

        public void CancelRecording()
        {
            recordingGeneration++;
            waitingForPermission = false;
            if (!recordingNow) return;
            recordingNow = false;

#if UNITY_ANDROID && !UNITY_EDITOR
            if (usingNativeSession)
            {
                usingNativeSession = false;
                if (activity != null && speechRecognizer != null)
                {
                    activity.Call("runOnUiThread", new AndroidJavaRunnable(() =>
                    {
                        try { speechRecognizer.Call("cancel"); } catch { }
                    }));
                }
                if (assistant) assistant.SetStatus("AI · CLOSED");
                return;
            }
#endif

            Microphone.End(null);
            if (recording) Destroy(recording);
            recording = null;
            if (assistant) assistant.SetStatus("AI · CLOSED");
        }

        void StopAndSubmit()
        {
            if (!recordingNow || !recording) return;
            int samplePosition = Mathf.Max(0, Microphone.GetPosition(null));
            int freq = recording.frequency;
            int ch = recording.channels;
            float durationSec = freq > 0 ? (float)samplePosition / freq : 0f;
            Microphone.End(null);
            recordingNow = false;
            DiagLastMicStatus = "Stopped: " + samplePosition + " samples (" + durationSec.ToString("F2") + "s, " + ch + "ch @ " + freq + "Hz)";
            Debug.Log("[IXR-DIAG][VOICE] Recording stop: " + DiagLastMicStatus);
            if (samplePosition < sampleRate / 4)
            {
                DiagLastMicStatus += " — TOO SHORT (<0.25s)";
                Debug.LogWarning("[IXR-DIAG][VOICE] Recording discarded (too short): " + samplePosition + " samples");
                if (assistant) assistant.SetStatus("AI · RECORDING TOO SHORT");
                Destroy(recording); recording = null; return;
            }
            float[] samples = new float[samplePosition * ch];
            recording.GetData(samples, 0);
            byte[] wav = EncodeWav(samples, ch, freq);
            Destroy(recording); recording = null;
            Debug.Log("[IXR-DIAG][VOICE] Uploading WAV metadata only (bytes=" + wav.Length + ", duration=" + durationSec.ToString("F2") + "s) — raw audio NOT logged.");
            if (assistant) assistant.SubmitAudioWav(wav);
        }

        static byte[] EncodeWav(float[] samples, int channels, int frequency)
        {
            using (var stream = new MemoryStream())
            using (var writer = new BinaryWriter(stream))
            {
                int dataLength = samples.Length * 2;
                writer.Write(System.Text.Encoding.ASCII.GetBytes("RIFF")); writer.Write(36 + dataLength);
                writer.Write(System.Text.Encoding.ASCII.GetBytes("WAVEfmt ")); writer.Write(16); writer.Write((short)1);
                writer.Write((short)channels); writer.Write(frequency); writer.Write(frequency * channels * 2);
                writer.Write((short)(channels * 2)); writer.Write((short)16);
                writer.Write(System.Text.Encoding.ASCII.GetBytes("data")); writer.Write(dataLength);
                for (int i = 0; i < samples.Length; i++) writer.Write((short)Mathf.RoundToInt(Mathf.Clamp(samples[i], -1f, 1f) * 32767f));
                return stream.ToArray();
            }
        }

        void OnDestroy()
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            if (activity != null && speechRecognizer != null)
            {
                var target = speechRecognizer;
                speechRecognizer = null;
                activity.Call("runOnUiThread", new AndroidJavaRunnable(() =>
                {
                    try
                    {
                        target.Call("cancel");
                        target.Call("destroy");
                        target.Dispose();
                    }
                    catch { }
                }));
            }
#endif
        }
    }
}
