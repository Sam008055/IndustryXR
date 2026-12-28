using System;
using UnityEngine;

namespace TwinSight
{
    public sealed class QuestTextToSpeech : MonoBehaviour
    {
        [Range(.5f, 1.5f)] public float speechRate = .95f;
        [Range(.5f, 1.5f)] public float pitch = 1f;

        public bool IsReady { get; private set; }
        public string LastStatus { get; private set; } = "uninitialized";

#if UNITY_ANDROID && !UNITY_EDITOR
        const string HorizonOsTtsPackage = "com.oculus.systemintelligence";
        const string PreferredNeuralTtsPackage = "com.k2fsa.sherpa.onnx.tts.engine";

        AndroidJavaObject activity;
        AndroidJavaObject engine;
        TtsListener listener;
        string queuedText;
        bool triedAlternateEngine;

        sealed class TtsListener : AndroidJavaProxy
        {
            readonly QuestTextToSpeech owner;
            public TtsListener(QuestTextToSpeech target) : base("android.speech.tts.TextToSpeech$OnInitListener") { owner = target; }
            public void onInit(int status) { owner.OnInitialized(status); }
        }

        void Start()
        {
            try
            {
                using (var unityPlayer = new AndroidJavaClass("com.unity3d.player.UnityPlayer"))
                    activity = unityPlayer.GetStatic<AndroidJavaObject>("currentActivity");
                if (activity == null)
                {
                    LastStatus = "no_activity";
                    Debug.LogWarning("[IXR-DIAG][TTS] UnityPlayer.currentActivity is null; Android TTS disabled.");
                    return;
                }
                listener = new TtsListener(this);
                CreateEngineOnUiThread(null);
            }
            catch (Exception ex)
            {
                LastStatus = "start_failed: " + ex.Message;
                Debug.LogWarning("[IXR-DIAG][TTS] Start exception: " + ex.Message);
            }
        }

        void CreateEngineOnUiThread(string enginePackage)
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
                    Debug.Log("[IXR-DIAG][TTS] Created Android TextToSpeech (engine=" + (string.IsNullOrEmpty(enginePackage) ? "default" : enginePackage) + ").");
                }
                catch (Exception ex)
                {
                    LastStatus = "create_failed: " + ex.Message;
                    Debug.LogWarning("[IXR-DIAG][TTS] Failed to create Android TextToSpeech: " + ex.Message);
                }
            }));
        }

        void OnInitialized(int status)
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
                            LastStatus = "retrying_alt_tts(" + status + ")";
                            Debug.LogWarning("[IXR-DIAG][TTS] Default TTS init failed (status=" + status + "), retrying with " + PreferredNeuralTtsPackage + ".");
                            CreateEngineOnUiThread(PreferredNeuralTtsPackage);
                            return;
                        }
                        IsReady = false;
                        LastStatus = "init_failed(" + status + ")";
                        Debug.LogWarning("[IXR-DIAG][TTS] Android TextToSpeech init failed (status=" + status + "). Check Horizon OS TTS voice/engine settings.");
                        return;
                    }

                    int langRes = ConfigureLanguage();
                    if (langRes < 0 && !triedAlternateEngine)
                    {
                        string altEngine = FindAlternateEnginePackage();
                        if (!string.IsNullOrEmpty(altEngine))
                        {
                            triedAlternateEngine = true;
                            LastStatus = "switching_engine(" + altEngine + ")";
                            Debug.Log("[IXR-DIAG][TTS] Default engine unsupported (langRes=" + langRes + "), switching to " + altEngine + ".");
                            CreateEngineOnUiThread(altEngine);
                            return;
                        }
                    }

                    IsReady = true;
                    ConfigureAudioAttributes();
                    engine.Call<int>("setSpeechRate", Mathf.Clamp(speechRate, 0.5f, 1.5f));
                    engine.Call<int>("setPitch", Mathf.Clamp(pitch, 0.5f, 1.5f));
                    LastStatus = "ready";
                    Debug.Log("[IXR-DIAG][TTS] Android TextToSpeech ready (rate=" + speechRate + ", pitch=" + pitch + ").");

                    if (!string.IsNullOrWhiteSpace(queuedText))
                    {
                        string text = queuedText;
                        queuedText = null;
                        SpeakOnUiThread(text);
                    }
                }
                catch (Exception ex)
                {
                    IsReady = false;
                    LastStatus = "config_failed: " + ex.Message;
                    Debug.LogWarning("[IXR-DIAG][TTS] OnInitialized exception: " + ex.Message);
                }
            }));
        }

        string FindAlternateEnginePackage()
        {
            if (engine == null) return "";
            try
            {
                using (var list = engine.Call<AndroidJavaObject>("getEngines"))
                {
                    if (list == null) return "";
                    int count = list.Call<int>("size");
                    string fallback = "";
                    for (int i = 0; i < count; i++)
                    {
                        using (var info = list.Call<AndroidJavaObject>("get", i))
                        {
                            string pkg = info.Get<string>("name");
                            if (pkg == PreferredNeuralTtsPackage) return pkg;
                            if (string.IsNullOrEmpty(fallback) && !string.IsNullOrEmpty(pkg) && pkg != HorizonOsTtsPackage)
                                fallback = pkg;
                        }
                    }
                    return fallback;
                }
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[IXR-DIAG][TTS] getEngines failed: " + ex.Message);
                return "";
            }
        }

        int ConfigureLanguage()
        {
            try
            {
                using (var localeClass = new AndroidJavaClass("java.util.Locale"))
                using (var usLocale = localeClass.GetStatic<AndroidJavaObject>("US"))
                {
                    int langRes = engine.Call<int>("setLanguage", usLocale);
                    if (langRes >= 0) return langRes;
                    using (var enLocale = localeClass.GetStatic<AndroidJavaObject>("ENGLISH"))
                    {
                        langRes = engine.Call<int>("setLanguage", enLocale);
                        if (langRes >= 0) return langRes;
                    }
                    using (var defLocale = localeClass.CallStatic<AndroidJavaObject>("getDefault"))
                        langRes = engine.Call<int>("setLanguage", defLocale);
                    Debug.LogWarning("[IXR-DIAG][TTS] setLanguage fallback result=" + langRes);
                    return langRes;
                }
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[IXR-DIAG][TTS] setLanguage exception: " + ex.Message);
                return -2;
            }
        }

        void ConfigureAudioAttributes()
        {
            try
            {
                using (var builder = new AndroidJavaObject("android.media.AudioAttributes$Builder"))
                {
                    // USAGE_MEDIA = 1, CONTENT_TYPE_SPEECH = 1
                    using (builder.Call<AndroidJavaObject>("setUsage", 1)) { }
                    using (builder.Call<AndroidJavaObject>("setContentType", 1)) { }
                    using (var attrs = builder.Call<AndroidJavaObject>("build"))
                    {
                        engine.Call<int>("setAudioAttributes", attrs);
                    }
                }
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[IXR-DIAG][TTS] setAudioAttributes skipped: " + ex.Message);
            }
        }

        public void Speak(string text)
        {
            text = (text ?? "").Trim();
            if (text.Length == 0) return;
            if (!IsReady || engine == null || activity == null)
            {
                queuedText = text;
                Debug.Log("[IXR-DIAG][TTS] Queued speech until TTS ready (status=" + LastStatus + ", len=" + text.Length + ").");
                return;
            }
            activity.Call("runOnUiThread", new AndroidJavaRunnable(() => SpeakOnUiThread(text)));
        }

        void SpeakOnUiThread(string text)
        {
            if (engine == null) return;
            IntPtr textRef = IntPtr.Zero;
            IntPtr uttRef = IntPtr.Zero;
            try
            {
                // Avoid passing C# null to AndroidJavaObject.Call (causes NoSuchMethodError on Bundle).
                // Use raw JNI for exact speak(CharSequence, int, Bundle, String) signature.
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
                        jargs[1].i = 0; // TextToSpeech.QUEUE_FLUSH
                        jargs[2].l = paramsBundle.GetRawObject();
                        jargs[3].l = uttRef;
                        int res = AndroidJNI.CallIntMethod(engine.GetRawObject(), mid, jargs);
                        LastStatus = res == 0 ? "speaking" : ("speak_error(" + res + ")");
                        Debug.Log("[IXR-DIAG][TTS] speak() result=" + res + " (len=" + text.Length + ")");
                        if (res != 0)
                            Debug.LogWarning("[IXR-DIAG][TTS] speak() returned error code " + res);
                    }
                }
                else
                {
                    AndroidJNI.ExceptionClear();
                    using (var emptyMap = new AndroidJavaObject("java.util.HashMap"))
                    {
                        int res = engine.Call<int>("speak", text, 0, emptyMap);
                        LastStatus = res == 0 ? "speaking_legacy" : ("speak_legacy_error(" + res + ")");
                        Debug.Log("[IXR-DIAG][TTS] legacy speak() result=" + res + " (len=" + text.Length + ")");
                    }
                }
            }
            catch (Exception ex)
            {
                LastStatus = "speak_exception: " + ex.Message;
                Debug.LogWarning("[IXR-DIAG][TTS] speak() exception: " + ex.Message);
            }
            finally
            {
                if (textRef != IntPtr.Zero) AndroidJNI.DeleteLocalRef(textRef);
                if (uttRef != IntPtr.Zero) AndroidJNI.DeleteLocalRef(uttRef);
            }
        }

        public void Stop()
        {
            queuedText = null;
            if (activity == null || engine == null) return;
            activity.Call("runOnUiThread", new AndroidJavaRunnable(() =>
            {
                try { engine.Call<int>("stop"); }
                catch { }
            }));
        }

        void OnDestroy()
        {
            if (activity == null || engine == null) return;
            var target = engine;
            engine = null;
            IsReady = false;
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
#else
        public void Speak(string text) { Debug.Log("TwinSight TTS: " + text); }
        public void Stop() { }
#endif
    }
}
