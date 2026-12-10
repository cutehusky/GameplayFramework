using Frameworks.Scripts.Utils;
using UnityEngine;

namespace Frameworks.Scripts.Core.GameRule
{
    public class GameRuleBase: AutoRegisterSceneSingleton<GameRuleBase>
    {
        public override void OnInstanceDestroy()
        {
            Debug.Log("GameRuleBase instance destroyed.");
        }
        
        public override void OnInstanceInitialize()
        {
            Debug.Log("GameRuleBase instance initialized.");
        }
    }
}