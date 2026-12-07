using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem.UI;

namespace TwinSight
{
    public static class InputSystemUiBootstrap
    {
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void ConfigureEventSystems()
        {
            foreach (var eventSystem in Object.FindObjectsByType<EventSystem>(FindObjectsSortMode.None))
            {
                var legacyModule = eventSystem.GetComponent<StandaloneInputModule>();
                if (legacyModule)
                {
                    legacyModule.enabled = false;
                    Object.Destroy(legacyModule);
                }

                if (!eventSystem.GetComponent<InputSystemUIInputModule>())
                    eventSystem.gameObject.AddComponent<InputSystemUIInputModule>();
            }
        }
    }
}
