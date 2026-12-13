// Define the IgnoresAccessChecksToAttribute class required to use publicized assemblies at runtime.
// Define the class only if the project is built by Plugin Loader, because the Krafs.Publicizer
// provides this already if the project is built directly in an IDE or by running msbuild.
#if !LOCAL_BUILD

/* Uncomment to enable publicizer support (the namespace declaration below goes with it)

namespace System.Runtime.CompilerServices;
 
// This code is required in production when the plugin is built by a remote loader.
[AttributeUsage(AttributeTargets.Assembly, AllowMultiple = true)]
public sealed class IgnoresAccessChecksToAttribute : Attribute
{
    public IgnoresAccessChecksToAttribute(string assemblyName)
    {
        AssemblyName = assemblyName;
    }

    public string AssemblyName { get; }
}

*/

#endif
