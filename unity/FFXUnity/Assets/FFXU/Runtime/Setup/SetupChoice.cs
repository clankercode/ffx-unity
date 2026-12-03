#nullable enable
using System;
using System.IO;
using UnityEngine;

namespace FFXU.Runtime.Setup
{
    [Serializable]
    public sealed class SetupChoice
    {
        public string gameDirectory = "";
        public int cacheFormat;
        public string language = "en";

        public static SetupChoice? Load(string dataDirectory)
        {
            try
            {
                var choice = JsonUtility.FromJson<SetupChoice>(File.ReadAllText(Path.Combine(dataDirectory, "setup.json")));
                return choice != null && !string.IsNullOrWhiteSpace(choice.gameDirectory) ? choice : null;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { return null; }
        }

        public void Save(string dataDirectory)
        {
            Directory.CreateDirectory(dataDirectory);
            string path = Path.Combine(dataDirectory, "setup.json");
            string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllText(temp, JsonUtility.ToJson(this, true));
                if (File.Exists(path)) File.Replace(temp, path, null);
                else File.Move(temp, path);
            }
            finally { File.Delete(temp); }
        }
    }
}
