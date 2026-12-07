using UnityEngine;

namespace TwinSight
{
    // The headset-specific gesture recognizer calls these methods. Speech-to-text
    // supplies final words through CompleteTranscription.
    public sealed class AssistantGestureBridge : MonoBehaviour
    {
        public GroqAssistantController assistant;

        void Awake()
        {
            if (!assistant) assistant = FindObjectOfType<GroqAssistantController>();
        }

        public void AssistantGestureRecognized()
        {
            if (assistant && assistant.statusText) assistant.statusText.text = "AI · LISTENING";
        }

        public void CompleteTranscription(string words)
        {
            assistant?.SubmitWords(words);
        }

        public void CancelListening()
        {
            if (assistant && assistant.statusText) assistant.statusText.text = "AI · WAITING FOR WORDS";
        }
    }
}
