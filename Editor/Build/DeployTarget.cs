using System;
using System.Collections.Generic;

namespace Clain.Unity.Editor.Build
{
    [Serializable]
    public class DeployTarget
    {
        public string name;
        public string command;
        public string args;
        public string headersTemplate; // optional
        public List<EnvFlag> envFlags = new();
    }
}
