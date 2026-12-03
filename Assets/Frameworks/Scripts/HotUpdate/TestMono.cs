using UnityEngine;

namespace Frameworks.Scripts.HotUpdate
{
    public class TestMono: MonoBehaviour
    {
        private void Awake()
        {
            Debug.Log("TestMono Awake 123");
        }
        
        public void Update()
        {
            transform.Rotate(Vector3.up, 20f * Time.deltaTime);
        }
    }
}