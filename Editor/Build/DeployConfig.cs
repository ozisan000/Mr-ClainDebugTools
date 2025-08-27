using System;
using System.Collections.Generic;
namespace Clain.Unity.Editor.Build
{
    [Serializable]
    public class DeployConfig
    {
        public string publishDir = "Builds/WebGL";
        public List<DeployTarget> targets = new();
        public string defaultTarget;
    }
}
