using TMPro;
using UnityEngine;

namespace Frameworks.Scripts.UI
{
    [RequireComponent(typeof(TMP_Text))]
    public class FontScaler : MonoBehaviour
    {
        [Tooltip("Optional: Clamp the maximum scale so giant OS text doesn't break your UI layout.")]
        [SerializeField] private float minScale = 0.8f;
        [SerializeField] private float maxScale = 1.5f;

        private TMP_Text _tmpText;
        private float _baseFontSize;
        private float _baseMinSize;
        private float _baseMaxSize;
        private bool _initialized;

        private void Awake()
        {
            _tmpText = GetComponent<TMP_Text>();
            _baseFontSize = _tmpText.fontSize;
            _baseMinSize = _tmpText.fontSizeMin;
            _baseMaxSize = _tmpText.fontSizeMax;
            _initialized = true;
        }

        private void OnEnable()
        {
            ApplySystemScale();
        }

        private void OnApplicationFocus(bool hasFocus)
        {
            // Re-apply if the user changed OS font settings while the app was in the background
            if (hasFocus && _initialized)
            {
                ApplySystemScale();
            }
        }

        public void ApplySystemScale()
        {
            float rawScale = GetSystemFontScale();
            float clampedScale = Mathf.Clamp(rawScale, minScale, maxScale);

            _tmpText.fontSize = _baseFontSize * clampedScale;

            // Also scale Auto-Size bounds if Auto-Size is enabled
            if (_tmpText.enableAutoSizing)
            {
                _tmpText.fontSizeMin = _baseMinSize * clampedScale;
                _tmpText.fontSizeMax = _baseMaxSize * clampedScale;
            }
        }

        private float GetSystemFontScale()
        {
#if UNITY_ANDROID && !UNITY_EDITOR
        try
        {
            using (var unityPlayer = new AndroidJavaClass("com.unity3d.player.UnityPlayer"))
            using (var activity = unityPlayer.GetStatic<AndroidJavaObject>("currentActivity"))
            using (var resources = activity.Call<AndroidJavaObject>("getResources"))
            using (var config = resources.Call<AndroidJavaObject>("getConfiguration"))
            {
                return config.Get<float>("fontScale");
            }
        }
        catch { return 1.0f; }

#elif UNITY_IOS && !UNITY_EDITOR
        // Requires a small Objective-C bridge (see Step 2)
        return _GetiOSFontScale();
#else
            return 1.0f;
#endif
        }

#if UNITY_IOS && !UNITY_EDITOR
    [System.Runtime.InteropServices.DllImport("__Internal")]
    private static extern float _GetiOSFontScale();
#endif
    }
}
