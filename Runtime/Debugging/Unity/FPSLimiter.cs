using UnityEngine;
using NaughtyAttributes;
namespace Clain.Debugging
{
    public class FPSLimiter : MonoBehaviour
    {
        [SerializeField]
        private bool onLimit = false;
        [SerializeField, ShowIf("onLimit")]
        private int limitFPS = 60;

        // Start is called once before the first execution of Update after the MonoBehaviour is created
        void Start()
        {
            ChangeFrameRate();
        }

        private void OnValidate()
        {
            ChangeFrameRate();
        }

        private void ChangeFrameRate()
        {
            if (onLimit)
            {
                Application.targetFrameRate = limitFPS;
            }
            else
            {
                Application.targetFrameRate = UNLIMITED_FPS;
            }
        }

        public const int UNLIMITED_FPS = -1;
    }
}
