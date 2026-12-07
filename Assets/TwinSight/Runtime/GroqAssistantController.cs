using System;
using System.Collections;
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;
using UnityEngine;
using UnityEngine.Networking;
using UnityEngine.UI;

namespace TwinSight
{
    public sealed class GroqAssistantController : MonoBehaviour
    {
        public MachineStateRegistry stateRegistry;
        public Text transcriptText;
        public Text responseText;
        public Text statusText;
        public InputField desktopTestInput;
        public QuestTextToSpeech speechOutput;
        [Tooltip("HTTPS endpoint of the deployed TwinSight Groq proxy. Never put a Groq API key in this project.")]
        public string proxyEndpoint = "https://YOUR-WORKER.workers.dev/assistant";
        [Range(5, 60)] public int requestTimeoutSeconds = 30;

        [Serializable]
        sealed class ProxyRequest
        {
            public string question;
            public string machineState;
        }

        [Serializable]
        sealed class ProxyResponse
        {
            public string answer;
            public string error;
        }

        [Serializable]
        sealed class TranscriptionResponse
        {
            public string text;
            public string error;
        }

        void Awake()
        {
            if (!stateRegistry) stateRegistry = FindObjectOfType<MachineStateRegistry>();
            if (!speechOutput) speechOutput = GetComponent<QuestTextToSpeech>();
            if (!speechOutput) speechOutput = gameObject.AddComponent<QuestTextToSpeech>();
        }

        public void SubmitDesktopTest()
        {
            if (!desktopTestInput) return;
            string words = desktopTestInput.text;
            desktopTestInput.text = "";
            SubmitWords(words);
        }

        // Speech-to-text and the desktop test field both pass final words here.
        public void SubmitWords(string words)
        {
            words = (words ?? "").Trim();
            if (words.Length == 0) return;
            if (transcriptText) transcriptText.text = "YOU\n" + words;
            StartCoroutine(RequestAnswer(words));
        }

        public void SubmitAudioWav(byte[] wavBytes)
        {
            if (wavBytes == null || wavBytes.Length == 0)
            {
                SetResult("AI · TRANSCRIPTION FAILED", "The recording contained no audio.");
                return;
            }
            StartCoroutine(RequestTranscription(wavBytes));
        }

        public void SetStatus(string value)
        {
            if (statusText) statusText.text = value;
        }

        IEnumerator RequestTranscription(byte[] wavBytes)
        {
            string target = (proxyEndpoint ?? "").Trim().Replace("/assistant", "/transcribe");
            if (target.Length == 0 || target.Contains("YOUR-WORKER"))
            {
                SetResult("AI PROXY NOT CONFIGURED", "Assign the deployed /assistant HTTPS URL in GroqAssistantController.");
                yield break;
            }
            var form = new List<IMultipartFormSection>
            {
                new MultipartFormFileSection("file", wavBytes, "quest-question.wav", "audio/wav")
            };
            using (var request = UnityWebRequest.Post(target, form))
            {
                request.timeout = requestTimeoutSeconds;
                SetStatus("AI · TRANSCRIBING");
                yield return request.SendWebRequest();
                string body = request.downloadHandler != null ? request.downloadHandler.text : "";
                var parsed = string.IsNullOrWhiteSpace(body) ? null : JsonUtility.FromJson<TranscriptionResponse>(body);
                if (request.result != UnityWebRequest.Result.Success)
                {
                    string detail = parsed != null && !string.IsNullOrWhiteSpace(parsed.error) ? parsed.error : request.error;
                    SetResult("AI · TRANSCRIPTION FAILED", detail);
                    yield break;
                }
                string words = parsed != null ? (parsed.text ?? "").Trim() : "";
                if (words.Length == 0)
                {
                    SetResult("AI · TRANSCRIPTION FAILED", "No speech was recognized.");
                    yield break;
                }
                SubmitWords(words);
            }
        }

        IEnumerator RequestAnswer(string words)
        {
            string target = (proxyEndpoint ?? "").Trim();
            if (target.Length == 0 || target.Contains("YOUR-WORKER"))
            {
                SetResult("AI PROXY NOT CONFIGURED", "Assign the deployed /assistant HTTPS URL in GroqAssistantController.");
                yield break;
            }

            string state = stateRegistry ? stateRegistry.GetMachineStateJson() : "{\"error\":\"state registry unavailable\"}";
            var payload = new ProxyRequest { question = words, machineState = state };
            byte[] body = Encoding.UTF8.GetBytes(JsonUtility.ToJson(payload));

            using (var request = new UnityWebRequest(target, "POST"))
            {
                request.uploadHandler = new UploadHandlerRaw(body);
                request.downloadHandler = new DownloadHandlerBuffer();
                request.timeout = requestTimeoutSeconds;
                request.SetRequestHeader("Content-Type", "application/json");
                SetStatus("AI · THINKING");
                yield return request.SendWebRequest();

                string responseBody = request.downloadHandler != null ? request.downloadHandler.text : "";
                var parsed = string.IsNullOrWhiteSpace(responseBody) ? null : JsonUtility.FromJson<ProxyResponse>(responseBody);
                if (request.result != UnityWebRequest.Result.Success)
                {
                    string detail = parsed != null && !string.IsNullOrWhiteSpace(parsed.error)
                        ? parsed.error : request.error;
                    SetResult("AI REQUEST FAILED", detail);
                    yield break;
                }

                string answer = ToPlainText(parsed != null && !string.IsNullOrWhiteSpace(parsed.answer)
                    ? parsed.answer : "The proxy returned no answer.");
                SetResult("AI · READY", answer);
                if (speechOutput) speechOutput.Speak(answer);
            }
        }

        void SetResult(string status, string response)
        {
            if (statusText) statusText.text = status;
            if (responseText) responseText.text = "ASSISTANT\n" + ToPlainText(response);
        }

        public static string ToPlainText(string value)
        {
            string text = (value ?? "").Replace("\r\n", "\n").Replace('\r', '\n');
            text = Regex.Replace(text, @"```[^\n]*\n?", "");
            text = text.Replace("`", "");
            text = Regex.Replace(text, @"(?m)^\s{0,3}#{1,6}\s*", "");
            text = Regex.Replace(text, @"(?m)^\s*>\s?", "");
            text = Regex.Replace(text, @"(?m)^\s*[-+*]\s+", "");
            text = Regex.Replace(text, @"\[([^\]]+)\]\([^)]+\)", "$1");
            text = Regex.Replace(text, @"</?(?:b|strong|i|em)>", "", RegexOptions.IgnoreCase);
            text = text.Replace("**", "").Replace("__", "").Replace("*", "");
            text = Regex.Replace(text, @"\n{3,}", "\n\n");
            return text.Trim();
        }
    }
}
