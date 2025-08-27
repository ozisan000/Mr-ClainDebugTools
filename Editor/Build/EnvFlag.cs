using System;
namespace Clain.Unity.Editor.Build
{
    [Serializable]
    public class EnvFlag
    {
        public string[] env;
        public string prefix;
        public string position = "prepend"; // or "append"
        public bool required = false;
        public bool unique = true;
        public string style = "space";      // "space" or "equals"
    }
}
