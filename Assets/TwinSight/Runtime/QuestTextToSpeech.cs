using System;
using System.Collections;
using System.Text;
using UnityEngine;
using UnityEngine.Networking;

namespace TwinSight
{
    public sealed class QuestTextToSpeech : MonoBehaviour
    {
        public GroqAssistantController assistant;
        [Tooltip("Synthesize speech through the Vercel gateway (/tts -> Sarvam AI Bulbul v3 with auto language detection).")]
        public bool useServerSarvamTts = true;
        [Tooltip("Optional fallback to Android built-in TextToSpeech when Sarvam /tts is unreachable or disabled.")]
        public bool allowBuiltinFallback = false;
        [Range(8, 30)] public int requestTimeoutSeconds = 18;
        [Range(0.5f, 1.5f)] public float speechRate = 1.0f;
        [Range(0.5f, 1.5f)] public float pitch = 1.0f;

        public bool IsReady { get; private set; }
        public string LastStatus { get; private set; } = "initializing";
        public string LastDetectedLanguage { get; private set; } = "";

        AudioSource audioSource;
        AudioClip activeClip;
        Coroutine activeSpeechCoroutine;
        UnityWebRequest activeTtsRequest;
        int speechGeneration;

        [Serializable]
        sealed class TtsRequestPayload
        {
            public string text;
        }

        void Awake()
        {
            EnsureAudioSource();
            if (!assistant) assistant = FindObjectOfType<GroqAssistantController>();
        }

        void Start()
        {
            if (useServerSarvamTts)
            {
                IsReady = true;
                LastStatus = "sarvam_ready";
            }
#if UNITY_ANDROID && !UNITY_EDITOR
            if (allowBuiltinFallback) InitBuiltinAndroidTts();
#endif
        }

        void EnsureAudioSource()
        {
            if (audioSource) return;
            audioSource = GetComponent<AudioSource>();
            if (!audioSource) audioSource = gameObject.AddComponent<AudioSource>();
            audioSource.playOnAwake = false;
            audioSource.loop = false;
            audioSource.spatialBlend = 0f;
            audioSource.volume = 1f;
        }

        public void Speak(string text)
        {
            string clean = (text ?? "").Trim();
            if (clean.Length == 0) return;

            Stop();
            int myGen = ++speechGeneration;

            if (useServerSarvamTts)
            {
                string baseUrl = ResolveGatewayBaseUrl();
                if (!string.IsNullOrEmpty(baseUrl))
                {
                    activeSpeechCoroutine = StartCoroutine(RequestAndPlaySarvam(baseUrl, clean, myGen));
                    return;
                }
                LastStatus = "gateway_unconfigured";
            }

            FallbackOrLog(clean);
        }

        string ResolveGatewayBaseUrl()
        {
            if (!assistant) assistant = FindObjectOfType<GroqAssistantController>();
            return assistant ? assistant.ResolveGatewayBaseUrl() : "";
        }

        IEnumerator RequestAndPlaySarvam(string baseUrl, string cleanText, int myGen)
        {
            LastStatus = "synthesizing";
            var payload = new TtsRequestPayload { text = cleanText };
            byte[] body = Encoding.UTF8.GetBytes(JsonUtility.ToJson(payload));

            using (var request = new UnityWebRequest(baseUrl + "/tts", "POST"))
            {
                activeTtsRequest = request;
                request.uploadHandler = new UploadHandlerRaw(body);
                request.downloadHandler = new DownloadHandlerBuffer();
                request.timeout = Mathf.Clamp(requestTimeoutSeconds, 8, 30);
                request.SetRequestHeader("Content-Type", "application/json");

                yield return request.SendWebRequest();
                if (myGen != speechGeneration) yield break;
                activeTtsRequest = null;
                activeSpeechCoroutine = null;

                if (request.result != UnityWebRequest.Result.Success)
                {
                    LastStatus = "http_" + request.responseCode;
                    Debug.LogWarning("[IXR-DIAG][TTS] Sarvam /tts failed (" + request.responseCode + "): " + request.error);
                    if (allowBuiltinFallback) FallbackOrLog(cleanText);
                    yield break;
                }

                byte[] wavBytes = request.downloadHandler != null ? request.downloadHandler.data : null;
                string langHeader = request.GetResponseHeader("X-Sarvam-Language");
                if (!string.IsNullOrEmpty(langHeader)) LastDetectedLanguage = langHeader.Trim();

                if (!TryCreateAudioClipFromWav(wavBytes, out AudioClip clip, out string wavErr))
                {
                    LastStatus = "wav_decode_error";
                    Debug.LogWarning("[IXR-DIAG][TTS] Failed decoding Sarvam WAV (" + wavErr + ").");
                    if (allowBuiltinFallback) FallbackOrLog(cleanText);
                    yield break;
                }

                EnsureAudioSource();
                ReleaseActiveClip();
                activeClip = clip;
                audioSource.clip = clip;
                audioSource.Play();
                LastStatus = "speaking_sarvam(" + (string.IsNullOrEmpty(LastDetectedLanguage) ? "auto" : LastDetectedLanguage) + ")";
                Debug.Log("[IXR-DIAG][TTS] Playing Sarvam TTS audio (lang=" + LastDetectedLanguage + ", bytes=" + wavBytes.Length + ", sec=" + clip.length.ToString("F2") + ").");
            }
        }

        void ReleaseActiveClip()
        {
            if (audioSource && audioSource.isPlaying) audioSource.Stop();
            if (audioSource) audioSource.clip = null;
            if (activeClip)
            {
                Destroy(activeClip);
                activeClip = null;
            }
        }

        public static bool TryCreateAudioClipFromWav(byte[] wavBytes, out AudioClip clip, out string error)
        {
            clip = null;
            error = "";
            if (wavBytes == null || wavBytes.Length < 44)
            {
                error = "buffer too short";
                return false;
            }
            if (wavBytes[0] != 'R' || wavBytes[1] != 'I' || wavBytes[2] != 'F' || wavBytes[3] != 'F' ||
                wavBytes[8] != 'W' || wavBytes[9] != 'A' || wavBytes[10] != 'V' || wavBytes[11] != 'E')
            {
                error = "missing RIFF/WAVE header";
                return false;
            }

            int pos = 12;
            int channels = 1;
            int sampleRate = 22050;
            int bitsPerSample = 16;
            bool foundFmt = false;
            int dataOffset = -1;
            int dataSize = 0;

            while (pos + 8 <= wavBytes.Length)
            {
                string chunkId = Encoding.ASCII.GetString(wavBytes, pos, 4);
                int chunkSize = BitConverter.ToInt32(wavBytes, pos + 4);
                pos += 8;
                if (chunkSize < 0 || pos + chunkSize > wavBytes.Length)
                {
                    if (chunkId == "data" && pos < wavBytes.Length)
                    {
                        dataOffset = pos;
                        dataSize = wavBytes.Length - pos;
                    }
                    break;
                }

                if (chunkId == "fmt " && chunkSize >= 16)
                {
                    int audioFormat = BitConverter.ToInt16(wavBytes, pos);
                    if (audioFormat != 1)
                    {
                        error = "unsupported WAV format " + audioFormat;
                        return false;
                    }
                    channels = BitConverter.ToInt16(wavBytes, pos + 2);
                    sampleRate = BitConverter.ToInt32(wavBytes, pos + 4);
                    bitsPerSample = BitConverter.ToInt16(wavBytes, pos + 14);
                    foundFmt = true;
                }
                else if (chunkId == "data")
                {
                    dataOffset = pos;
                    dataSize = chunkSize;
                    break;
                }

                pos += chunkSize + (chunkSize & 1);
            }

            if (!foundFmt || dataOffset < 0 || dataSize <= 0 || channels <= 0 || sampleRate <= 0 || bitsPerSample != 16)
            {
                error = "invalid PCM fmt/data chunks (bits=" + bitsPerSample + ", ch=" + channels + ", hz=" + sampleRate + ")";
                return false;
            }

            int totalSamples = dataSize / (2 * channels);
            if (totalSamples <= 0)
            {
                error = "zero audio samples";
                return false;
            }

            float[] floatSamples = new float[totalSamples * channels];
            int totalValues = totalSamples * channels;
            for (int i = 0; i < totalValues; i++)
            {
                short s = BitConverter.ToInt16(wavBytes, dataOffset + i * 2);
                floatSamples[i] = s / 32768f;
            }

            clip = AudioClip.Create("SarvamTTS", totalSamples, channels, sampleRate, false);
            clip.SetData(floatSamples, 0);
            return true;
        }

        public void Stop()
        {
            speechGeneration++;
            if (activeSpeechCoroutine != null)
            {
                StopCoroutine(activeSpeechCoroutine);
                activeSpeechCoroutine = null;
            }
            if (activeTtsRequest != null)
            {
                try { activeTtsRequest.Abort(); } catch { }
                activeTtsRequest = null;
            }
            ReleaseActiveClip();
#if UNITY_ANDROID && !UNITY_EDITOR
            StopBuiltinAndroidTts();
#endif
        }

        void OnDestroy()
        {
            Stop();
#if UNITY_ANDROID && !UNITY_EDITOR
            ShutdownBuiltinAndroidTts();
#endif
        }

        void FallbackOrLog(string text)
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            if (allowBuiltinFallback)
            {
                SpeakBuiltinAndroidTts(text);
                return;
            }
#endif
            Debug.Log("[IXR-DIAG][TTS] Speech skipped (Sarvam TTS unavailable; status=" + LastStatus + ").");
        }

#if UNITY_ANDROID && !UNITY_EDITOR
        const string HorizonOsTtsPackage = "com.oculus.systemintelligence";
        const string PreferredNeuralTtsPackage = "com.k2fsa.sherpa.onnx.tts.engine";

        AndroidJavaObject activity;
        AndroidJavaObject engine;
        TtsListener listener;
        string queuedBuiltinText;
        bool builtinReady;
        bool triedAlternateEngine;

        sealed class TtsListener : AndroidJavaProxy
        {
            readonly QuestTextToSpeech owner;
            public TtsListener(QuestTextToSpeech target) : base("android.speech.tts.TextToSpeech$OnInitListener") { owner = target; }
            public void onInit(int status) { owner.OnBuiltinInitialized(status); }
        }

        void InitBuiltinAndroidTts()
        {
            try
            {
                using (var unityPlayer = new AndroidJavaClass("com.unity3d.player.UnityPlayer"))
                    activity = unityPlayer.GetStatic<AndroidJavaObject>("currentActivity");
                if (activity == null) return;
                listener = new TtsListener(this);
                CreateBuiltinEngineOnUiThread(null);
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[IXR-DIAG][TTS] Builtin fallback init failed: " + ex.Message);
            }
        }

        void CreateBuiltinEngineOnUiThread(string enginePackage)
        {
            if (activity == null) return;
            activity.Call("runOnUiThread", new AndroidJavaRunnable(() =>
            {
                try
                {
                    if (engine != null)
                    {
                        try { engine.Call("shutdown"); engine.Dispose(); } catch { }
                        engine = null;
                    }
                    engine = string.IsNullOrEmpty(enginePackage)
                        ? new AndroidJavaObject("android.speech.tts.TextToSpeech", activity, listener)
                        : new AndroidJavaObject("android.speech.tts.TextToSpeech", activity, listener, enginePackage);
                }
                catch { }
            }));
        }

        void OnBuiltinInitialized(int status)
        {
            if (activity == null) return;
            activity.Call("runOnUiThread", new AndroidJavaRunnable(() =>
            {
                try
                {
                    if (status != 0 || engine == null)
                    {
                        if (!triedAlternateEngine)
                        {
                            triedAlternateEngine = true;
                            CreateBuiltinEngineOnUiThread(PreferredNeuralTtsPackage);
                        }
                        return;
                    }
                    using (var localeClass = new AndroidJavaClass("java.util.Locale"))
                    using (var usLocale = localeClass.GetStatic<AndroidJavaObject>("US"))
                        engine.Call<int>("setLanguage", usLocale);
                    engine.Call<int>("setSpeechRate", Mathf.Clamp(speechRate, 0.5f, 1.5f));
                    engine.Call<int>("setPitch", Mathf.Clamp(pitch, 0.5f, 1.5f));
                    builtinReady = true;
                    IsReady = true;
                    if (!string.IsNullOrWhiteSpace(queuedBuiltinText))
                    {
                        string t = queuedBuiltinText;
                        queuedBuiltinText = null;
                        SpeakBuiltinOnUiThread(t);
                    }
                }
                catch { }
            }));
        }

        void SpeakBuiltinAndroidTts(string text)
        {
            if (!builtinReady || engine == null || activity == null)
            {
                queuedBuiltinText = text;
                if (engine == null && activity == null) InitBuiltinAndroidTts();
                return;
            }
            activity.Call("runOnUiThread", new AndroidJavaRunnable(() => SpeakBuiltinOnUiThread(text)));
        }

        void SpeakBuiltinOnUiThread(string text)
        {
            if (engine == null) return;
            IntPtr textRef = IntPtr.Zero;
            IntPtr uttRef = IntPtr.Zero;
            try
            {
                IntPtr cls = engine.GetRawClass();
                IntPtr mid = AndroidJNI.GetMethodID(cls, "speak", "(Ljava/lang/CharSequence;ILandroid/os/Bundle;Ljava/lang/String;)I");
                if (mid != IntPtr.Zero)
                {
                    using (var paramsBundle = new AndroidJavaObject("android.os.Bundle"))
                    {
                        textRef = AndroidJNI.NewStringUTF(text);
                        uttRef = AndroidJNI.NewStringUTF("twinsight-answer");
                        var jargs = new jvalue[4];
                        jargs[0].l = textRef;
                        jargs[1].i = 0;
                        jargs[2].l = paramsBundle.GetRawObject();
                        jargs[3].l = uttRef;
                        AndroidJNI.CallIntMethod(engine.GetRawObject(), mid, jargs);
                    }
                }
            }
            catch { }
            finally
            {
                if (textRef != IntPtr.Zero) AndroidJNI.DeleteLocalRef(textRef);
                if (uttRef != IntPtr.Zero) AndroidJNI.DeleteLocalRef(uttRef);
            }
        }

        void StopBuiltinAndroidTts()
        {
            queuedBuiltinText = null;
            if (activity == null || engine == null) return;
            activity.Call("runOnUiThread", new AndroidJavaRunnable(() =>
            {
                try { engine.Call<int>("stop"); } catch { }
            }));
        }

        void ShutdownBuiltinAndroidTts()
        {
            if (activity == null || engine == null) return;
            var target = engine;
            engine = null;
            builtinReady = false;
            activity.Call("runOnUiThread", new AndroidJavaRunnable(() =>
            {
                try
                {
                    target.Call<int>("stop");
                    target.Call("shutdown");
                    target.Dispose();
                }
                catch { }
            }));
        }
#endif
    }
}
