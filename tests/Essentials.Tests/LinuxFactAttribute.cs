using System.Runtime.InteropServices;
using Xunit;

namespace Essentials.Tests;

/// <summary>A fact that needs Linux file permissions. Anywhere else it is reported as skipped, not as passed.</summary>
public sealed class LinuxFactAttribute : FactAttribute
{
    public LinuxFactAttribute()
    {
        if (!RuntimeInformation.IsOSPlatform(OSPlatform.Linux))
            Skip = "Needs Linux file permissions.";
    }
}
