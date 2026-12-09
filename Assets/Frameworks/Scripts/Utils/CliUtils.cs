using System;
using UnityEngine;

namespace Frameworks.Scripts.Utils
{
    public class CliUtils
    {
        public static T GetEnvVarValue<T>(string envVarName, T defaultValue = default)
        {
            var envVarValue = Environment.GetEnvironmentVariable(envVarName);
            if (string.IsNullOrEmpty(envVarValue))
            {
                return defaultValue;
            }
            
            try
            {
                return (T)Convert.ChangeType(envVarValue, typeof(T));
            }
            catch
            {
                Debug.LogWarning($"Invalid value for {envVarName}, using default: {defaultValue}");
                return defaultValue;
            }
        }
        
        public static T GetArgValue<T>(string argName, T defaultValue)
        {
            var args = Environment.GetCommandLineArgs();
            for (var i = 0; i < args.Length - 1; i++)
            {
                if (!args[i].Equals(argName, StringComparison.OrdinalIgnoreCase)) 
                    continue;
                try
                {
                    return (T)Convert.ChangeType(args[i + 1], typeof(T));
                }
                catch
                {
                    Debug.LogWarning($"Invalid value for {argName}, using default: {defaultValue}");
                }
            }
            return defaultValue;
        }
    }
}