using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Globalization;
using HarmonyLib;
using static Shared.Tools.SharedText;

namespace Shared.Tools;

// Declares the game method a manually installed patch targets, when the patch has no
// HarmonyPatch attribute for EnsureCode to read.
[AttributeUsage(AttributeTargets.Method | AttributeTargets.Class)]
public sealed class EnsureCodeTarget : Attribute
{
    public EnsureCodeTarget(Type targetType, string methodName, params Type[] argumentTypes)
    {
        TargetType = targetType;
        MethodName = methodName;
        ArgumentTypes = argumentTypes;
    }

    public Type TargetType { get; }
    public string MethodName { get; }
    public Type[] ArgumentTypes { get; }
}

// Attribute to mark prefix and suffix patch methods
// For usage examples please search this repo:
// https://github.com/viktor-ferenczi/performance-improvements
//
// ReSharper disable once ClassNeverInstantiated.Global
[AttributeUsage(AttributeTargets.Method)]
public class EnsureCode : Attribute
{
    // Allowed method body hashes in hexadecimal, multiple entries can be separated by a | (pipe) character
    private readonly string allowedHashes;

    private bool IsAllowed(string hash) => ContainsOrdinal($"|{allowedHashes}|", $"|{hash}|");

    public EnsureCode(string allowedHashes)
    {
        this.allowedHashes = allowedHashes;
    }

    public static IEnumerable<CodeChange> Verify()
    {
        var reflectedType = new StackTrace().GetFrame(1).GetMethod().ReflectedType;
        if (reflectedType == null)
            throw new InvalidOperationException("Cannot determine the caller's assembly");

        var callingAssembly = reflectedType.Assembly;
        return Verify(callingAssembly);
    }

    private static IEnumerable<CodeChange> Verify(Assembly pluginAssembly)
    {
        return AccessTools.GetTypesFromAssembly(pluginAssembly).SelectMany(Verify);
    }

    private static IEnumerable<CodeChange> Verify(Type patchType)
    {
        return AccessTools.GetDeclaredMethods(patchType).SelectMany(Verify);
    }

    private static IEnumerable<CodeChange> Verify(MethodInfo patchMethod)
    {
        var validateAttribute = patchMethod.GetCustomAttributes<EnsureCode>().FirstOrDefault();
        if (validateAttribute == null)
            return Enumerable.Empty<CodeChange>();

        return validateAttribute.VerifyMethod(patchMethod);
    }

    private static void LogOtherTranspilers(MethodBase target, Type patchType)
    {
        var others = Harmony
            .GetPatchInfo(target)
            ?.Transpilers.Where(t => t.PatchMethod.DeclaringType?.Assembly != patchType.Assembly)
            .Select(t => t.owner)
            .Distinct()
            .ToList();
        if (others?.Count > 0)
            Plugin.Common.Logger?.Info(
                $"{target.DeclaringType?.Name}.{target.Name} is also transpiled by {string.Join(", ", others)}"
            );
    }

    private IEnumerable<CodeChange> VerifyMethod(MethodInfo patchMethod)
    {
        Plugin.Common.Logger?.Debug(
            $"Verifying patch method: {patchMethod.DeclaringType.Name}.{patchMethod.Name}"
        );

        var patchType = patchMethod.DeclaringType;
        if (patchType == null)
            throw new InvalidOperationException(
                $"Method info has no DeclaringType: {patchMethod.Name}"
            );

        // A manually installed patch may name its target explicitly instead of using
        // HarmonyPatch attributes that PatchAll would act on.
        var explicitTarget =
            patchMethod.GetCustomAttributes<EnsureCodeTarget>().FirstOrDefault()
            ?? patchType.GetCustomAttributes<EnsureCodeTarget>().FirstOrDefault();
        if (explicitTarget != null)
        {
            MethodInfo target =
                explicitTarget.ArgumentTypes.Length == 0
                    ? AccessTools.Method(
                        explicitTarget.TargetType,
                        explicitTarget.MethodName
                    )
                    : AccessTools.Method(
                        explicitTarget.TargetType,
                        explicitTarget.MethodName,
                        explicitTarget.ArgumentTypes
                    );
            if (target == null)
                throw new InvalidOperationException(
                    $"Could not resolve the EnsureCode target {explicitTarget.TargetType.Name}.{explicitTarget.MethodName}"
                );
            int targetHash = target.HashBody();
            string actual = targetHash.ToString("x8", CultureInfo.InvariantCulture);
            if (!IsAllowed(actual))
                yield return new CodeChange(target, null, allowedHashes, actual);
            else
                LogOtherTranspilers(target, patchType);
            yield break;
        }

        // The Harmony target can be declared on the patch method (the older style) or on its
        // enclosing patch class (the style used throughout this repository). Support both.
        var methodPatch = patchMethod.GetCustomAttributes<HarmonyPatch>().FirstOrDefault();
        var typePatch = patchType.GetCustomAttributes<HarmonyPatch>().FirstOrDefault();
        var patch = methodPatch ?? typePatch;
        if (patch == null)
            yield break;

        var patchedType = patch.info.declaringType ?? typePatch?.info.declaringType;
        if (patchedType == null)
        {
            // A bare [HarmonyPatch] class can list its targets through [HarmonyTargetMethods].
            MethodInfo targetMethods =
                patchType
                    .GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static)
                    .FirstOrDefault(method =>
                        method.GetCustomAttributes<HarmonyTargetMethods>().Any()
                    );
            if (targetMethods == null)
                throw new InvalidOperationException(
                    $"Could not determine the patched type for patch method {patchType.Name}.{patchMethod.Name}"
                );

            foreach (
                MethodBase target in (IEnumerable<MethodBase>)
                    targetMethods.Invoke(null, null)
            )
            {
                int targetHash =
                    target is MethodInfo targetMethod
                        ? targetMethod.HashBody()
                        : ((ConstructorInfo)target).HashBody();
                string actual = targetHash.ToString("x8", CultureInfo.InvariantCulture);
                if (IsAllowed(actual))
                {
                    LogOtherTranspilers(target, patchType);
                    continue;
                }
                yield return new CodeChange(
                    target as MethodInfo,
                    target as ConstructorInfo,
                    allowedHashes,
                    actual
                );
            }
            yield break;
        }

        MethodInfo patchedMethod = null;
        ConstructorInfo patchedConstructor = null;
        switch (patch.info.methodType)
        {
            case MethodType.Getter:
                patchedMethod = AccessTools.PropertyGetter(patchedType, patch.info.methodName);
                break;

            case MethodType.Setter:
                patchedMethod = AccessTools.PropertySetter(patchedType, patch.info.methodName);
                break;

            case MethodType.Constructor:
                patchedConstructor = AccessTools.Constructor(
                    patchedType,
                    patch.info.argumentTypes
                );
                break;

            case MethodType.StaticConstructor:
                patchedConstructor = AccessTools.Constructor(
                    patchedType,
                    patch.info.argumentTypes,
                    true
                );
                break;

            default:
                patchedMethod = AccessTools.DeclaredMethod(
                    patchedType,
                    patch.info.methodName,
                    patch.info.argumentTypes
                );
                break;
        }

        if (patchedMethod == null && patchedConstructor == null)
            throw new InvalidOperationException(
                $"Could not get patched method information for {patchType.Name}.{patchMethod.Name}"
            );

        var methodBodyHash = (
            patchedMethod != null ? patchedMethod.HashBody() : patchedConstructor.HashBody()
        ).ToString("x8", CultureInfo.InvariantCulture);
        if (IsAllowed(methodBodyHash))
        {
            LogOtherTranspilers((MethodBase)patchedMethod ?? patchedConstructor, patchType);
            yield break;
        }

        yield return new CodeChange(
            patchedMethod,
            patchedConstructor,
            allowedHashes,
            methodBodyHash
        );
    }
}
